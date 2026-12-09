using System;
using System.Collections.Generic;
using System.Linq;
using GMStudio.Models;

namespace GMStudio.Core;

internal enum AudioPhase { Stopped, Playing, Paused, FadingIn, FadingOut, Finished, Error }
internal enum AudioCommand { Toggle, Play, Pause, Stop, Restart, Seek }

internal sealed record AudioStatus(AudioPhase Phase = AudioPhase.Stopped, double Position = 0,
    double Duration = 0, double? VolumePreview = null, string? Error = null, bool CommandFade = false)
{
    internal static readonly AudioStatus Stopped = new();
    internal bool IsActive => Phase is AudioPhase.Playing or AudioPhase.Paused or AudioPhase.FadingIn or AudioPhase.FadingOut;
    internal bool OffersPause => Phase is AudioPhase.Playing or AudioPhase.FadingIn
        || (Phase == AudioPhase.FadingOut && !CommandFade);
}

internal sealed class AudioMixer(Func<string, IAudioVoice> open, Func<string, bool>? exists = null) : IDisposable
{
    private sealed class Track(AudioSettings settings)
    {
        internal AudioSettings Settings = settings;
        internal IAudioVoice? Voice;
        internal AudioPhase Phase;
        internal AudioCommand? Pending;
        internal double Envelope;
        internal double Position;
        internal double Duration = settings.Asset.DurationSeconds ?? 0;
        internal double? Preview;
        internal string? Error;
    }

    private readonly Dictionary<Guid, Track> _tracks = new();
    internal double Master { get; set; } = 1;
    internal bool Muted { get; set; }
    internal bool HasRunningTracks => _tracks.Values.Any(IsRunning);

    internal void Sync(IReadOnlyDictionary<Guid, AudioSettings> desired)
    {
        foreach (var id in _tracks.Keys.Where(id => !desired.ContainsKey(id)).ToArray())
        {
            Close(_tracks[id]);
            _tracks.Remove(id);
        }

        foreach (var (id, settings) in desired)
        {
            if (!_tracks.TryGetValue(id, out var track))
            {
                _tracks.Add(id, NewTrack(settings));
                continue;
            }

            if (track.Settings.Asset != settings.Asset)
            {
                Close(track);
                _tracks[id] = NewTrack(settings);
                continue;
            }

            if (track.Settings == settings)
                continue;

            track.Settings = settings;
            Run(track, () =>
            {
                if (track.Voice is { } voice)
                    voice.Loop = settings.Loop;
                Advance(track, 0);
            });
        }
    }

    private Track NewTrack(AudioSettings settings) => exists?.Invoke(settings.Asset.LocalPath) == false
        ? new Track(settings) { Phase = AudioPhase.Error, Error = "Audio file unavailable. Use Edit to relink." }
        : new Track(settings);

    internal Dictionary<Guid, AudioStatus> Snapshot() => _tracks.ToDictionary(
        pair => pair.Key, pair => new AudioStatus(pair.Value.Phase, pair.Value.Position, pair.Value.Duration,
            pair.Value.Preview, pair.Value.Error, pair.Value.Pending.HasValue));

    internal void PreviewVolume(Guid id, double? volume)
    {
        if (!_tracks.TryGetValue(id, out var track))
            return;

        track.Preview = volume;
        Run(track, () => ApplyGain(track));
    }

    internal void StopAll()
    {
        foreach (var (id, track) in _tracks)
        {
            if (track.Phase is not (AudioPhase.Stopped or AudioPhase.Finished or AudioPhase.Error))
                Execute(id, AudioCommand.Stop);
        }
    }

    internal void Execute(Guid id, AudioCommand command, double fraction = 0)
    {
        if (!_tracks.TryGetValue(id, out var track))
            return;

        Run(track, () =>
        {
            if (command == AudioCommand.Toggle)
                command = track.Pending == null && IsRunning(track)
                    ? AudioCommand.Pause : AudioCommand.Play;

            switch (command)
            {
                case AudioCommand.Play:
                case AudioCommand.Restart:
                    bool wasRunning = IsRunning(track);
                    var voice = GetVoice(track);
                    if (command == AudioCommand.Restart || track.Position >= track.Duration || track.Phase == AudioPhase.Finished)
                    {
                        voice.Seek(0);
                        track.Position = 0;
                    }
                    track.Pending = null;
                    track.Phase = CanFade(track) && track.Envelope < 1 ? AudioPhase.FadingIn : AudioPhase.Playing;
                    if (!CanFade(track))
                        track.Envelope = 1;
                    ApplyGain(track);
                    if (!wasRunning || voice.Ended)
                        voice.Play();
                    break;
                case AudioCommand.Pause:
                case AudioCommand.Stop:
                    if (track.Voice == null || !IsRunning(track) || !CanFade(track) || track.Envelope <= 0)
                        FinishCommand(track, command);
                    else
                    {
                        track.Pending = command;
                        track.Phase = AudioPhase.FadingOut;
                    }
                    break;
                case AudioCommand.Seek:
                    var source = GetVoice(track);
                    double position = Math.Clamp(fraction, 0, 1) * track.Duration;
                    position = Math.Min(position, Math.Max(0, track.Duration - 0.001));
                    source.Seek(position);
                    track.Position = position;
                    if (track.Phase is AudioPhase.Finished or AudioPhase.Error)
                        track.Phase = AudioPhase.Stopped;
                    break;
            }
        });
    }

    internal void Tick(double elapsed)
    {
        foreach (var track in _tracks.Values)
        {
            if (track.Voice != null && IsRunning(track))
                Run(track, () => Advance(track, elapsed));
        }
    }

    private static bool IsRunning(Track track) =>
        track.Phase is AudioPhase.Playing or AudioPhase.FadingIn or AudioPhase.FadingOut;

    private static bool CanFade(Track track) => track.Settings.Fade && track.Settings.FadeSeconds > 0;

    private IAudioVoice GetVoice(Track track)
    {
        if (track.Voice != null)
            return track.Voice;

        var voice = open(track.Settings.Asset.LocalPath);
        track.Voice = voice;
        track.Error = null;
        track.Duration = voice.Duration;
        if (!double.IsFinite(track.Duration) || track.Duration <= 0)
            throw new InvalidOperationException("The file has no playable duration.");

        voice.Loop = track.Settings.Loop;
        ApplyGain(track);
        return voice;
    }

    private void Advance(Track track, double elapsed)
    {
        if (track.Voice is not { } voice)
            return;

        if (!IsRunning(track))
        {
            ApplyGain(track);
            return;
        }

        if (voice.Ended)
        {
            if (track.Pending is { } command)
                FinishCommand(track, command);
            else
            {
                Close(track);
                track.Position = track.Duration;
                track.Phase = AudioPhase.Finished;
            }
            return;
        }

        double position = voice.Position;
        if (double.IsFinite(position))
            track.Position = Math.Clamp(position, 0, track.Duration);
        bool fade = CanFade(track);
        double fadeSeconds = track.Settings.FadeSeconds;
        if (track.Pending is { } pending)
        {
            track.Envelope = fade ? Math.Max(0, track.Envelope - elapsed / fadeSeconds) : 0;
            if (track.Envelope == 0)
            {
                FinishCommand(track, pending);
                return;
            }
        }
        else
        {
            double remaining = track.Duration - track.Position;
            double window = Math.Min(fadeSeconds, track.Duration / 2);
            double target = fade && !track.Settings.Loop ? Math.Clamp(remaining / window, 0, 1) : 1;
            double rampWindow = track.Settings.Loop ? fadeSeconds : window;
            if (target < track.Envelope && elapsed > 0)
                rampWindow = Math.Min(rampWindow, remaining + elapsed);
            double ramp = fade ? elapsed / rampWindow : 1;
            track.Envelope += Math.Clamp(target - track.Envelope, -ramp, ramp);
            track.Phase = target < 1 ? AudioPhase.FadingOut
                : track.Envelope < 1 ? AudioPhase.FadingIn : AudioPhase.Playing;
        }

        ApplyGain(track);
    }

    private void ApplyGain(Track track)
    {
        if (track.Voice is { } voice)
            voice.Gain = (track.Preview ?? track.Settings.Volume) * track.Envelope * (Muted ? 0 : Master);
    }

    private static void FinishCommand(Track track, AudioCommand command)
    {
        track.Pending = null;
        track.Envelope = 0;
        if (command == AudioCommand.Pause && track.Voice is { } voice && !voice.Ended)
        {
            voice.Gain = 0;
            voice.Pause();
            double position = voice.Position;
            if (double.IsFinite(position))
                track.Position = Math.Clamp(position, 0, track.Duration);
            track.Phase = AudioPhase.Paused;
        }
        else
        {
            Close(track);
            track.Position = 0;
            track.Phase = AudioPhase.Stopped;
        }
    }

    private static void Run(Track track, Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Close(track);
            track.Phase = AudioPhase.Error;
            track.Error = ex.Message;
        }
    }

    private static void Close(Track track)
    {
        var voice = track.Voice;
        track.Voice = null;
        track.Pending = null;
        track.Envelope = 0;
        if (voice != null)
        {
            try { voice.Dispose(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { track.Error = ex.Message; }
        }
    }

    public void Dispose()
    {
        foreach (var track in _tracks.Values)
            Close(track);
        _tracks.Clear();
    }
}

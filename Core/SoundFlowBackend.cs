using System;
using System.IO;
using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Components;
using SoundFlow.Enums;
using SoundFlow.Providers;
using SoundFlow.Structs;

namespace GMStudio.Core;

internal interface IAudioVoice : IDisposable
{
    double Position { get; }
    double Duration { get; }
    bool Ended { get; }
    bool Loop { set; }
    double Gain { set; }
    void Play();
    void Pause();
    void Seek(double seconds);
}

internal sealed class SoundFlowBackend : IDisposable
{
    private MiniAudioEngine? _engine;
    private AudioPlaybackDevice? _device;

    internal static double Validate(string path)
    {
        using var engine = new MiniAudioEngine();
        using var stream = File.OpenRead(path);
        using var provider = new StreamDataProvider(engine, AudioFormat.Dvd, stream);
        if (provider.Length <= 0 || !provider.CanSeek)
            throw new InvalidDataException("This audio file has no seekable audio.");
        return (double)provider.Length / (provider.SampleRate * AudioFormat.Dvd.Channels);
    }

    internal IAudioVoice Open(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new FileNotFoundException("Audio file unavailable. Use Edit to relink.");

        var stream = File.OpenRead(path);
        StreamDataProvider? provider = null;
        SoundPlayer? player = null;
        try
        {
            _engine ??= new MiniAudioEngine();
            provider = new StreamDataProvider(_engine, AudioFormat.Dvd, stream);
            if (provider.Length <= 0 || !provider.CanSeek)
                throw new InvalidDataException("This audio file has no seekable audio.");
            if (_device == null)
            {
                var device = _engine.InitializePlaybackDevice(null, AudioFormat.Dvd);
                try { device.Start(); }
                catch { device.Dispose(); throw; }
                _device = device;
            }
            player = new SoundPlayer(_engine, _device.Format, provider) { Volume = 0 };
            _device.MasterMixer.AddComponent(player);
            return new Voice(_device, player, provider);
        }
        catch
        {
            player?.Dispose();
            provider?.Dispose();
            stream.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        try { _device?.Dispose(); }
        finally { _engine?.Dispose(); }
    }

    private sealed class Voice(AudioPlaybackDevice device, SoundPlayer player, StreamDataProvider provider) : IAudioVoice
    {
        public double Position => player.Time;
        public double Duration => player.Duration;
        public bool Ended => player.State == PlaybackState.Stopped;
        public bool Loop { set => player.IsLooping = value; }
        public double Gain { set => player.Volume = (float)value; }
        public void Play() => player.Play();
        public void Pause() => player.Pause();
        public void Seek(double seconds)
        {
            if (!player.Seek(TimeSpan.FromSeconds(seconds)))
                throw new IOException("The audio source could not seek to that position.");
        }

        public void Dispose()
        {
            try { player.Stop(); }
            finally
            {
                try { device.MasterMixer.RemoveComponent(player); }
                finally
                {
                    try { player.Dispose(); }
                    finally { provider.Dispose(); }
                }
            }
        }
    }
}

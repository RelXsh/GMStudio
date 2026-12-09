using System;
using System.IO;
using SoundFlow.Abstracts;
using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Components;
using SoundFlow.Enums;
using SoundFlow.Interfaces;
using SoundFlow.Metadata.Models;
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
        using var provider = new DecoderStream(engine, stream);
        return provider.Duration;
    }

    internal IAudioVoice Open(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new FileNotFoundException("Audio file unavailable. Use Edit to relink.");

        var stream = File.OpenRead(path);
        DecoderStream? provider = null;
        SoundPlayer? player = null;
        try
        {
            _engine ??= new MiniAudioEngine();
            provider = new DecoderStream(_engine, stream);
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

    // Keep length and cursor in the decoder's output format. Source metadata can use
    // a different sample rate or channel count and overstate the playable duration.
    private sealed class DecoderStream : ISoundDataProvider
    {
        private readonly Stream _stream;
        private readonly ISoundDecoder _decoder;

        internal DecoderStream(AudioEngine engine, Stream stream)
        {
            _stream = stream;
            _decoder = engine.CreateDecoder(stream, out _, AudioFormat.Dvd);
            Length = _decoder.Length;
            if (Length <= 0 || !_stream.CanSeek || _decoder.SampleRate <= 0 || _decoder.Channels <= 0)
            {
                _decoder.Dispose();
                throw new InvalidDataException("This audio file has no seekable audio.");
            }
        }

        public int Position { get; private set; }
        public int Length { get; }
        public int SampleRate => _decoder.SampleRate;
        public SampleFormat SampleFormat => _decoder.SampleFormat;
        public bool CanSeek => _stream.CanSeek;
        public bool IsDisposed { get; private set; }
        public SoundFormatInfo? FormatInfo => null;
        internal double Duration => (double)Length / SampleRate / _decoder.Channels;

        public event EventHandler<EventArgs>? EndOfStreamReached
        {
            add => _decoder.EndOfStreamReached += value;
            remove => _decoder.EndOfStreamReached -= value;
        }

        public event EventHandler<PositionChangedEventArgs>? PositionChanged;

        public int ReadBytes(Span<float> buffer)
        {
            int count = _decoder.Decode(buffer);
            Position += count;
            PositionChanged?.Invoke(this, new PositionChangedEventArgs(Position));
            return count;
        }

        public void Seek(int position)
        {
            if (!_decoder.Seek(position))
                throw new IOException("The audio source could not seek to that position.");
            Position = position;
            PositionChanged?.Invoke(this, new PositionChangedEventArgs(Position));
        }

        public void Dispose()
        {
            if (IsDisposed)
                return;
            IsDisposed = true;
            try { _decoder.Dispose(); }
            finally { _stream.Dispose(); }
        }
    }

    private sealed class Voice(AudioPlaybackDevice device, SoundPlayer player, DecoderStream provider) : IAudioVoice
    {
        public double Position => player.Time;
        public double Duration => provider.Duration;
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

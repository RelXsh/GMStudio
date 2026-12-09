using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Threading;
using GMStudio.Models;

namespace GMStudio.Core;

internal sealed class AudioService : IDisposable
{
    private readonly BlockingCollection<Action<AudioMixer>> _commands = new();
    private readonly Thread _thread;
    private IReadOnlyDictionary<Guid, AudioStatus> _snapshot = new Dictionary<Guid, AudioStatus>();
    private Dictionary<Guid, AudioSettings> _desired = new();
    private int _closed;

    internal AudioService()
    {
        _thread = new Thread(Work) { IsBackground = true, Name = "GMStudio audio controls" };
        _thread.Start();
    }

    internal AudioStatus Get(Guid id) =>
        Snapshot.TryGetValue(id, out var state) ? state : AudioStatus.Stopped;

    internal IReadOnlyDictionary<Guid, AudioStatus> Snapshot => Volatile.Read(ref _snapshot);

    internal void Sync(IEnumerable<AudioObject> widgets, bool replace = false)
    {
        var next = widgets.ToDictionary(widget => widget.Id, widget => widget.Settings);
        if (!replace && next.Count == _desired.Count
            && next.All(item => _desired.TryGetValue(item.Key, out var settings) && settings == item.Value))
            return;

        _desired = next;
        Post(mixer =>
        {
            if (replace)
                mixer.Sync(new Dictionary<Guid, AudioSettings>());
            mixer.Sync(next);
        });
    }

    internal void Send(Guid id, AudioCommand command, double fraction = 0) =>
        Post(mixer => mixer.Execute(id, command, fraction));

    internal void Preview(Guid id, double? volume) => Post(mixer => mixer.PreviewVolume(id, volume));
    internal void StopAll() => Post(mixer => mixer.StopAll());
    internal void SetMaster(double volume, bool muted) => Post(mixer =>
    {
        mixer.Master = volume;
        mixer.Muted = muted;
        mixer.Tick(0);
    });

    private void Post(Action<AudioMixer> action)
    {
        if (Volatile.Read(ref _closed) == 0)
            _commands.Add(action);
    }

    private void Work()
    {
        using var backend = new SoundFlowBackend();
        using var mixer = new AudioMixer(backend.Open, path => Path.IsPathFullyQualified(path) && File.Exists(path));
        var clock = Stopwatch.StartNew();
        var refresh = Stopwatch.StartNew();
        while (Volatile.Read(ref _closed) == 0)
        {
            bool command = _commands.TryTake(out var action, mixer.HasRunningTracks ? 10 : Timeout.Infinite);
            double elapsed = clock.Elapsed.TotalSeconds;
            clock.Restart();
            mixer.Tick(elapsed);
            if (Volatile.Read(ref _closed) != 0)
                break;
            action?.Invoke(mixer);
            if (command || refresh.ElapsedMilliseconds >= 80)
            {
                Volatile.Write(ref _snapshot, mixer.Snapshot());
                refresh.Restart();
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
            return;

        _commands.CompleteAdding();
        _thread.Join(TimeSpan.FromMilliseconds(250));
    }
}

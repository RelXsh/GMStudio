using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GMStudio.Controls;
using GMStudio.Core;
using GMStudio.Models;

namespace GMStudio.Views;

public partial class MainWindow
{
    private static readonly FilePickerFileType AudioFileType = new("Audio files")
    {
        Patterns = ["*.wav", "*.mp3", "*.flac"]
    };

    private readonly Dictionary<Guid, AudioRow> _audioRows = new();

    private void InitializeAudioMixer()
    {
        Closed += (_, _) => Board.CloseAudio();
        Board.AudioUpdated += () =>
        {
            if (AudioPanel.IsVisible)
                RefreshAudioMixer();
        };
        Board.EditAudioRequested += async track => await EditAudioAsync(track);
        MasterAudioVolume.ValueChanged += (_, _) => ApplyMasterAudio();
        MuteAudio.IsCheckedChanged += (_, _) => ApplyMasterAudio();
    }

    private void ApplyMasterAudio()
    {
        bool muted = MuteAudio.IsChecked == true;
        MuteAudio.Content = muted ? "Unmute" : "Mute";
        Board.SetMasterAudio(MasterAudioVolume.Value, muted);
    }

    private void OnToggleAudioPanel(object? sender, RoutedEventArgs e)
    {
        AudioPanel.IsVisible = !AudioPanel.IsVisible;
        if (AudioPanel.IsVisible)
        {
            WidgetGallery.IsVisible = false;
            StagePanel.IsVisible = false;
            RefreshAudioMixer();
        }

        Board.Focus();
    }

    private void OnStopAllAudio(object? sender, RoutedEventArgs e) => Board.StopAllAudio();

    private void RefreshAudioMixer()
    {
        var tracks = Board.AudioWidgets.ToDictionary(track => track.Id);
        foreach (var id in _audioRows.Keys.Where(id => !tracks.ContainsKey(id)).ToArray())
        {
            if (_audioRows[id].Panel.Parent is Panel parent)
                parent.Children.Remove(_audioRows[id].Panel);
            _audioRows.Remove(id);
        }

        foreach (var track in tracks.Values)
        {
            if (!_audioRows.TryGetValue(track.Id, out var row) || !ReferenceEquals(row.Track, track))
            {
                if (row?.Panel.Parent is Panel oldParent)
                    oldParent.Children.Remove(row.Panel);
                _audioRows[track.Id] = row = new AudioRow(this, track);
            }

            row.Update(Board.GetAudioStatus(track.Id));
        }

        if (_audioRows.Values.Any(row => row.IsEditing))
            return;

        int active = 0;
        int inactive = 0;
        foreach (var row in _audioRows.Values)
        {
            bool isActive = row.IsActive;
            Panel target = isActive ? ActiveAudioRows : InactiveAudioRows;
            int index = isActive ? active++ : inactive++;
            row.SetExpanded(isActive);
            if (!ReferenceEquals(row.Panel.Parent, target))
            {
                (row.Panel.Parent as Panel)?.Children.Remove(row.Panel);
                target.Children.Insert(Math.Min(index, target.Children.Count), row.Panel);
            }
            else
            {
                int previous = target.Children.IndexOf(row.Panel);
                int destination = Math.Min(index, target.Children.Count - 1);
                if (previous != destination)
                    target.Children.Move(previous, destination);
            }
        }

        ActiveAudioCount.Text = $"Active players ({active})";
        InactiveAudio.Header = $"Inactive players ({inactive})";
    }

    private Task AddAudioAsync() => RunFileActionAsync(async () =>
    {
        var asset = await PickAudioAsync(this);
        if (asset != null)
            Board.AddAudio(new AudioSettings(Path.GetFileNameWithoutExtension(asset.LocalPath), asset, 1, false, false, 2));
    });

    private static async Task<AudioAsset?> PickAudioAsync(TopLevel window)
    {
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose audio", AllowMultiple = false, FileTypeFilter = [AudioFileType]
        });
        if (files.Count == 0)
            return null;

        string path = GetLocalPath(files[0]);
        try
        {
            double duration = await Task.Run(() => SoundFlowBackend.Validate(path));
            return new AudioAsset(path, duration);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException($"Could not open this audio file. {ex.Message}", ex);
        }

    }

    private async Task EditAudioAsync(AudioObject track)
    {
        var settings = track.Settings;
        var asset = settings.Asset;
        var name = new TextBox { Text = settings.Name };
        var fade = new TextBox { Text = settings.FadeSeconds.ToString(CultureInfo.CurrentCulture) };
        var path = new TextBlock { Text = asset.LocalPath, TextWrapping = TextWrapping.Wrap };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var replace = new Button { Content = "Replace or relink…" };
        var apply = new Button { Content = "Apply", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var dialog = new Window
        {
            Title = "Audio settings", Width = 430, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "Display name" }, name,
                    new TextBlock { Text = "Audio source" }, path, replace,
                    new TextBlock { Text = "Fade duration (seconds)" }, fade, error,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { apply, cancel } }
                }
            }
        };
        Avalonia.Automation.AutomationProperties.SetName(name, "Audio display name");
        Avalonia.Automation.AutomationProperties.SetName(fade, "Fade duration");
        ToolTip.SetTip(path, asset.LocalPath);
        replace.Click += async (_, _) =>
        {
            replace.IsEnabled = apply.IsEnabled = false;
            try
            {
                if (await PickAudioAsync(dialog) is { } updated)
                {
                    asset = updated;
                    path.Text = asset.LocalPath;
                    ToolTip.SetTip(path, asset.LocalPath);
                    error.Text = null;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                error.Text = ex.Message;
            }
            finally
            {
                replace.IsEnabled = apply.IsEnabled = true;
            }
        };
        apply.Click += (_, _) =>
        {
            string? title = name.Text?.Trim();
            if (string.IsNullOrEmpty(title) || !double.TryParse(fade.Text, NumberStyles.Float,
                CultureInfo.CurrentCulture, out double seconds) || !double.IsFinite(seconds) || seconds is < 0 or > 60)
            {
                error.Text = "Enter a display name and a fade duration from 0 to 60 seconds.";
                return;
            }

            dialog.Close(settings with { Name = title, FadeSeconds = seconds, Asset = asset });
        };
        cancel.Click += (_, _) => dialog.Close(null);
        if (await dialog.ShowDialog<AudioSettings?>(this) is { } result)
            Board.UpdateAudio(track, track.Settings with { Name = result.Name, FadeSeconds = result.FadeSeconds, Asset = result.Asset });
        Board.Focus();
    }

    private sealed class AudioRow
    {
        private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _status = new() { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
        private readonly TextBlock _time = new() { FontSize = 12 };
        private readonly Button _play;
        private readonly Button _loop;
        private readonly Button _fade;
        private readonly Button _edit;
        private readonly StackPanel _details;
        private readonly AudioSlider _volume;
        private readonly AudioSlider _seek;
        private AudioStatus _state = AudioStatus.Stopped;

        internal AudioRow(MainWindow window, AudioObject track)
        {
            Track = track;
            var board = window.Board;
            Button Button(string text, Action action)
            {
                var button = new Button { Content = text, Padding = new Thickness(6, 3) };
                button.Click += (_, _) => action();
                return button;
            }

            _play = Button("Play", () => board.AudioTransport(track, AudioCommand.Toggle));
            var locate = Button("Locate", () => board.LocateAudio(track));
            var stop = Button("Stop", () => board.AudioTransport(track, AudioCommand.Stop));
            var restart = Button("Restart", () => board.AudioTransport(track, AudioCommand.Restart));
            _loop = Button("Loop", () => board.UpdateAudio(track, track.Settings with { Loop = !track.Settings.Loop }));
            _fade = Button("Fade", () => board.UpdateAudio(track, track.Settings with { Fade = !track.Settings.Fade }));
            _edit = Button("Edit", () => _ = window.EditAudioAsync(track));

            void CommitVolume(double value)
            {
                board.UpdateAudio(track, track.Settings with { Volume = value });
                board.PreviewAudioVolume(track, null);
                window.RefreshAudioMixer();
            }

            _volume = new AudioSlider("Track volume", value => board.PreviewAudioVolume(track, value), CommitVolume);
            _seek = new AudioSlider("Playback position", null, value => board.AudioTransport(track, AudioCommand.Seek, value));
            _details = new StackPanel
            {
                Spacing = 3,
                Children =
                {
                    new WrapPanel { ItemSpacing = 4, LineSpacing = 4, Children = { stop, restart, _loop, _fade } },
                    _time, _seek.Control,
                    new TextBlock { Text = "Volume", FontSize = 12 }, _volume.Control
                }
            };
            Panel = new Border
            {
                Padding = new Thickness(7),
                Background = new SolidColorBrush(Color.Parse("#2B2D36")),
                Child = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        _title, _status,
                        new WrapPanel { ItemSpacing = 4, LineSpacing = 4, Children = { _play, locate, _edit } },
                        _details
                    }
                }
            };
        }

        internal AudioObject Track { get; }
        internal Border Panel { get; }
        internal bool IsActive => _state.IsActive;
        internal bool IsEditing => _volume.IsEditing || _seek.IsEditing;

        internal void SetExpanded(bool expanded)
        {
            _details.IsVisible = expanded;
            _status.IsVisible = expanded || _state.Error != null;
            _edit.IsVisible = expanded || _state.Error != null;
        }

        internal void Update(AudioStatus state)
        {
            _state = state;
            _title.Text = Track.Settings.Name;
            _status.Text = AudioWidgetLayout.StateText(state);
            ToolTip.SetTip(_status, state.Error);
            _time.Text = AudioWidgetLayout.TimeText(state);
            _play.Content = state.OffersPause ? "Pause" : "Play";
            _loop.Content = Track.Settings.Loop ? "Loop: on" : "Loop: off";
            _fade.Content = Track.Settings.Fade ? "Fade: on" : "Fade: off";
            _volume.Update(state.VolumePreview ?? Track.Settings.Volume);
            _seek.Control.IsEnabled = state.Duration > 0;
            _seek.Update(state.Duration > 0 ? state.Position / state.Duration : 0);
        }
    }

    private sealed class AudioSlider
    {
        private bool _updating;

        internal AudioSlider(string name, Action<double>? preview, Action<double> commit)
        {
            Control = new Slider { Minimum = 0, Maximum = 1, SmallChange = 0.02, LargeChange = 0.1 };
            Avalonia.Automation.AutomationProperties.SetName(Control, name);
            Control.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                if (e.GetCurrentPoint(Control).Properties.IsLeftButtonPressed)
                    IsEditing = true;
            }, RoutingStrategies.Tunnel);
            void Finish()
            {
                if (!IsEditing)
                    return;
                IsEditing = false;
                commit(Control.Value);
            }
            Control.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Finish(), RoutingStrategies.Bubble, handledEventsToo: true);
            Control.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => Finish(), RoutingStrategies.Bubble, handledEventsToo: true);
            Control.ValueChanged += (_, _) =>
            {
                if (_updating)
                    return;
                if (IsEditing)
                    preview?.Invoke(Control.Value);
                else
                    commit(Control.Value);
            };
        }

        internal Slider Control { get; }
        internal bool IsEditing { get; private set; }

        internal void Update(double value)
        {
            if (IsEditing)
                return;
            _updating = true;
            Control.Value = value;
            _updating = false;
        }
    }
}

using System;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using GMStudio.Models;

namespace GMStudio.Views;

public partial class MainWindow
{
    private sealed record WidgetRegistration(string Id, string Name, string Aliases, Func<Task> Create,
        string? Tooltip = null)
    {
        internal bool Matches(string term) =>
            Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || Aliases.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    private bool _widgetCreationRunning;

    private WidgetRegistration[] BuiltInWidgets() =>
    [
        new("rectangle", "Rectangle", "shape box", Immediate(Board.AddRectangle)),
        new("textNote", "Text note", "writing", Immediate(AddNote),
            "Edit a note with F2 or double-click"),
        new("image", "Image or map", "art picture png jpeg", AddImageAsync,
            "Double-click an unlocked image to crop it, or press L to lock or unlock it"),
        new("mini", "Portrait / Mini", "token circular character image pawn", () => AddImageAsync(isMini: true)),
        new("initiativeTracker", "Initiative tracker", "combat turn roster", AddInitiativeTrackerAsync),
        new("diceTray", "Dice tray", "roll d4 d6 d8 d10 d12 d20 d100", Immediate(Board.AddDiceTray)),
        new("enemyStatBlock", "Enemy stat block", "monster portrait properties", AddEnemyAsync),
        new("stage", "Stage", "region comment section navigation", () => EditStageAsync(null),
            "Group a region of the board and assign a navigation number"),
        new("counter", "Counter", "number score quantity", Immediate(() => Board.AddCounter(CounterState.Default))),
        new("healthTracker", "Health tracker", "counter hp health progress bar", Immediate(() => Board.AddCounter(
            CounterState.Default with { Title = "Health", Current = 20, Maximum = 20, ResetValue = 20,
                Accent = 0xFFEE8793, Mode = CounterDisplayMode.ProgressBar }))),
        new("resourceTracker", "Resource tracker", "counter ammo currency progress bar", Immediate(() => Board.AddCounter(
            CounterState.Default with { Title = "Resource", Current = 10, Maximum = 10, ResetValue = 10,
                Mode = CounterDisplayMode.ProgressBar }))),
        new("clock6", "Segment progress clock", "counter clock", Immediate(() => Board.AddCounter(CounterState.ProgressClock))),
        new("countdown", "Countdown tracker", "counter timer ticks", Immediate(() => Board.AddCounter(
            CounterState.Default with { Title = "Countdown", Current = 6, ResetValue = 6, ShowMaximum = true }))),
        new("audio", "Audio player", "audio music sound effect ambience soundtrack wav mp3 flac", AddAudioAsync)
    ];

    private static Func<Task> Immediate(Action create) => () =>
    {
        create();
        return Task.CompletedTask;
    };

    private void PopulateWidgetGallery()
    {
        foreach (var registration in BuiltInWidgets())
        {
            var button = new Button { Content = registration.Name, Tag = registration };
            button.Classes.Add("widget-entry");
            AutomationProperties.SetAutomationId(button, registration.Id);
            if (registration.Tooltip is { } tooltip)
                ToolTip.SetTip(button, tooltip);

            button.Click += async (_, _) => await CreateWidgetAsync(registration);
            WidgetEntries.Children.Add(button);
        }
    }

    private async Task CreateWidgetAsync(WidgetRegistration registration)
    {
        if (_widgetCreationRunning || !Editor.IsEnabled || Board.IsInteracting)
            return;

        _widgetCreationRunning = true;
        try
        {
            FinishNoteEdit(apply: true);
            await registration.Create();
        }
        finally
        {
            _widgetCreationRunning = false;
        }
    }
}

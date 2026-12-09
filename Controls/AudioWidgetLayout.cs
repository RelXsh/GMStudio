using System;
using Avalonia;
using Avalonia.Media;
using GMStudio.Core;
using GMStudio.Models;
using static GMStudio.Controls.BoardRenderer;

namespace GMStudio.Controls;

internal enum AudioAction { Toggle, Stop, Restart, Loop, Fade, Edit, Seek, Volume }

internal static class AudioWidgetLayout
{
    internal static readonly AudioAction[] Actions = Enum.GetValues<AudioAction>();
    private static readonly IBrush Surface = new SolidColorBrush(Color.Parse("#252933"));
    private static readonly IBrush Control = new SolidColorBrush(Color.Parse("#39465B"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#62C3AD"));

    internal static Rect HitBounds(Rect bounds, double scale, AudioAction action)
    {
        if (action is AudioAction.Seek or AudioAction.Volume)
            return new Rect(bounds.X + 12 * scale, bounds.Y + (action == AudioAction.Seek ? 80 : 132) * scale,
                bounds.Width - 24 * scale, 21 * scale);

        double width = (bounds.Width - 44 * scale) / 6;
        return new Rect(bounds.X + 12 * scale + (int)action * (width + 4 * scale), bounds.Y + 43 * scale,
            width, 27 * scale);
    }

    internal static string TimeText(AudioStatus status) => $"{Format(status.Position)} / {Format(status.Duration)}";

    private static string Format(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, TimeSpan.MaxValue.TotalSeconds / 2));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    internal static string StateText(AudioStatus status) => status.Phase switch
    {
        AudioPhase.FadingIn => "Fading in",
        AudioPhase.FadingOut => "Fading out",
        AudioPhase.Error => status.Error ?? "Audio unavailable",
        _ => status.Phase.ToString()
    };

    internal static void Draw(DrawingContext context, AudioObject widget, Rect bounds, double scale, AudioStatus status)
    {
        using var clip = context.PushClip(bounds);
        context.DrawRectangle(Surface, null, bounds);
        var settings = widget.Settings;
        DrawWidgetText(context, settings.Name, new Rect(bounds.X + 12 * scale, bounds.Y + 5 * scale,
            bounds.Width - 24 * scale, 20 * scale), 15 * scale);
        DrawWidgetText(context, StateText(status), new Rect(bounds.X + 12 * scale, bounds.Y + 25 * scale,
            bounds.Width - 24 * scale, 16 * scale), 11 * scale);
        foreach (var action in Actions)
        {
            Rect area = HitBounds(bounds, scale, action);
            if (action is AudioAction.Seek or AudioAction.Volume)
            {
                double position = action == AudioAction.Seek
                    ? status.Duration > 0 ? status.Position / status.Duration : 0
                    : status.VolumePreview ?? settings.Volume;
                var rail = new Rect(area.X, area.Center.Y - 2 * scale, area.Width, 4 * scale);
                context.FillRectangle(Control, rail);
                context.FillRectangle(Accent, new Rect(rail.Position, new Size(rail.Width * position, rail.Height)));
                context.DrawEllipse(Accent, null, new Point(rail.X + rail.Width * position, rail.Center.Y), 5 * scale, 5 * scale);
                continue;
            }

            string label = action switch
            {
                AudioAction.Toggle => status.OffersPause ? "Pause" : "Play",
                AudioAction.Stop => "Stop",
                AudioAction.Restart => "Restart",
                AudioAction.Loop => "Loop",
                AudioAction.Fade => "Fade",
                _ => "Edit"
            };
            bool enabled = action == AudioAction.Loop && settings.Loop || action == AudioAction.Fade && settings.Fade;
            context.DrawRectangle(enabled ? Accent : Control, null, area, 4 * scale, 4 * scale);
            var text = new Rect(area.X + 2 * scale, area.Y + 5 * scale, area.Width - 4 * scale, 19 * scale);
            DrawWidgetText(context, label, text, 11 * scale, TextAlignment.Center, enabled ? Brushes.Black : null);
        }

        DrawWidgetText(context, TimeText(status), new Rect(bounds.X + 12 * scale, bounds.Y + 101 * scale,
            bounds.Width - 24 * scale, 18 * scale), 12 * scale);
        DrawWidgetText(context, $"Volume   {(status.VolumePreview ?? settings.Volume):P0}",
            new Rect(bounds.X + 12 * scale, bounds.Y + 118 * scale, bounds.Width - 24 * scale, 17 * scale), 11 * scale);
    }
}

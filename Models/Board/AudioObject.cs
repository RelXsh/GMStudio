using System;
using System.IO;
using Avalonia;
using GMStudio.Models.Board;

namespace GMStudio.Models;

internal sealed record AudioAsset(string LocalPath, double? DurationSeconds = null)
{
    internal bool IsValid() => !string.IsNullOrWhiteSpace(LocalPath)
        && LocalPath.IndexOf('\0') < 0 && (Path.IsPathFullyQualified(LocalPath)
            || LocalPath.StartsWith('/') || LocalPath.StartsWith(@"\\", StringComparison.Ordinal)
            || (LocalPath.Length >= 3 && char.IsAsciiLetter(LocalPath[0]) && LocalPath[1] == ':'
                && LocalPath[2] is '/' or '\\'))
        && (DurationSeconds is null || (double.IsFinite(DurationSeconds.Value) && DurationSeconds > 0));
}

internal sealed record AudioSettings(string Name, AudioAsset Asset, double Volume, bool Loop, bool Fade, double FadeSeconds)
{
    internal bool IsValid() => !string.IsNullOrWhiteSpace(Name) && Asset?.IsValid() == true
        && double.IsFinite(Volume) && Volume is >= 0 and <= 1
        && double.IsFinite(FadeSeconds) && FadeSeconds is >= 0 and <= 60;
}

internal sealed class AudioObject : BoardObject
{
    internal const double MinimumWidth = 290;
    internal const double MinimumHeight = 166;

    internal AudioObject(AudioSettings settings)
    {
        Settings = settings;
        Size = new Size(340, 174);
    }

    internal AudioSettings Settings { get; set; }
}

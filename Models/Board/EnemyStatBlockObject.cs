using Avalonia;
using GMStudio.Models.Board;

namespace GMStudio.Models;

internal sealed class EnemyStatBlockObject : BoardObject
{
    internal const double MinimumWidth = 250;
    internal const double MinimumHeight = 140;

    internal EnemyStatBlockObject()
    {
        Size = new Size(340, 250);
    }

    internal EnemyStats State { get; set; } = new("Enemy", null, []);
}

internal sealed record EnemyProperty(string Name, string Value);
internal sealed record EnemyStats(string Name, BoardImage? Portrait, EnemyProperty[] Properties);

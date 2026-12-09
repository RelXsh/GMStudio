using System;
using Avalonia;
using GMStudio.Models.Board;

namespace GMStudio.Models;

internal sealed class DiceTrayObject : BoardObject
{
    internal const double MinimumWidth = 292;
    internal const double MinimumHeight = 136;
    internal static ReadOnlySpan<int> Dice => [4, 6, 8, 10, 12, 20, 100];

    internal DiceTrayObject()
    {
        Size = new Size(340, 146);
    }

    internal int SelectedDie { get; set; } = 20;
    internal DiceRoll? LastRoll { get; private set; }

    internal void Roll(int count)
    {
        var values = new int[count];
        for (int i = 0; i < values.Length; i++)
            values[i] = Random.Shared.Next(1, SelectedDie + 1);

        LastRoll = new DiceRoll(SelectedDie, values);
    }
}

internal sealed record DiceRoll(int Sides, int[] Values);

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using GMStudio.Models.Board;

namespace GMStudio.Models;

internal sealed class InitiativeTrackerObject : BoardObject
{
    internal const double MinimumWidth = 360;
    internal const double MinimumHeight = 120;

    internal InitiativeTrackerObject()
    {
        Size = new Size(380, 240);
    }

    internal InitiativeState State { get; set; } = new([], null);
}

internal sealed record InitiativeEntry(Guid Id, string Name, int? Initiative);

internal sealed record InitiativeState(InitiativeEntry[] Entries, Guid? ActiveId)
{
    internal int ActiveIndex => Array.FindIndex(Entries, entry => entry.Id == ActiveId);

    internal InitiativeState Step() => Entries.Length == 0
        ? this
        : this with { ActiveId = Entries[(ActiveIndex + 1) % Entries.Length].Id };

    internal InitiativeState Sort() => this with
    {
        Entries = Entries.OrderByDescending(entry => entry.Initiative).ToArray()
    };

    internal InitiativeState ClearInitiative() => new(
        Entries.Select(entry => entry with { Initiative = null }).ToArray(), null);

    internal bool IsValid()
    {
        if (Entries == null)
            return false;

        var ids = new HashSet<Guid>();
        return Entries.All(entry => entry != null && entry.Id != Guid.Empty && entry.Name != null && ids.Add(entry.Id))
            && (ActiveId == null || ids.Contains(ActiveId.Value));
    }
}

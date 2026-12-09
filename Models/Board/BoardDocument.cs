using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using GMStudio.Core;
using GMStudio.Models.Board;

namespace GMStudio.Models;

internal sealed record BoardDocument(int Version, BoardCamera Camera, BoardItem[] Objects)
{
    private const int OriginalVersion = 1;
    private const int ScaledWidgetsVersion = 2;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true
    };

    internal static BoardDocument Empty { get; } = new(OriginalVersion, new BoardCamera(0, 0, 1), []);

    internal static BoardDocument Capture(List<BoardObject> objects, Camera2D camera) =>
        new(objects.Exists(obj => obj.LayoutScale != 1) ? ScaledWidgetsVersion : OriginalVersion,
            new BoardCamera(camera.Position.X, camera.Position.Y, camera.Zoom),
            objects.ConvertAll(obj => (obj switch
            {
                RectangleObject => new BoardItem(obj.Id, "rectangle", obj.Position.X, obj.Position.Y,
                    obj.Size.Width, obj.Size.Height),
                TextNoteObject note => new BoardItem(note.Id, "textNote", note.Position.X, note.Position.Y,
                    note.Size.Width, note.Size.Height, note.Text),
                ImageObject image => new BoardItem(image.Id, "image", image.Position.X, image.Position.Y,
                    image.Size.Width, image.Size.Height, ImageData: image.Data, IsLocked: image.IsLocked),
                InitiativeTrackerObject tracker => new BoardItem(tracker.Id, "initiativeTracker", tracker.Position.X,
                    tracker.Position.Y, tracker.Size.Width, tracker.Size.Height, Tracker: tracker.State),
                DiceTrayObject tray => new BoardItem(tray.Id, "diceTray", tray.Position.X, tray.Position.Y,
                    tray.Size.Width, tray.Size.Height),
                EnemyStatBlockObject enemy => new BoardItem(enemy.Id, "enemyStatBlock", enemy.Position.X,
                    enemy.Position.Y, enemy.Size.Width, enemy.Size.Height,
                    Enemy: new SavedEnemy(enemy.State.Name, enemy.State.Portrait?.Data, enemy.State.Properties)),
                _ => throw new InvalidDataException("The board contains an unsupported object type.")
            }) with { LayoutScale = obj.LayoutScale }).ToArray());

    internal List<BoardObject> CreateObjects()
    {
        Validate();
        var objects = new List<BoardObject>(Objects.Length);
        foreach (var item in Objects)
        {
            BoardObject obj = item.Type switch
            {
                "rectangle" => new RectangleObject { Id = item.Id },
                "textNote" => new TextNoteObject { Id = item.Id, Text = item.Text! },
                "image" => new ImageObject(item.ImageData!) { Id = item.Id, IsLocked = item.IsLocked },
                "initiativeTracker" => new InitiativeTrackerObject { Id = item.Id, State = item.Tracker! },
                "diceTray" => new DiceTrayObject { Id = item.Id },
                "enemyStatBlock" => new EnemyStatBlockObject { Id = item.Id, State = item.Enemy!.CreateState() },
                _ => throw new InvalidDataException($"Unsupported board object type ({item.Type}).")
            };
            obj.Position = new Point(item.X, item.Y);
            obj.Size = new Size(item.Width, item.Height);
            obj.LayoutScale = item.LayoutScale;
            objects.Add(obj);
        }

        return objects;
    }

    internal static async Task<BoardDocument> ReadAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        var document = await JsonSerializer.DeserializeAsync<BoardDocument>(stream, JsonOptions)
            ?? throw new InvalidDataException("The board file is empty.");
        document.Validate();
        return document;
    }

    internal async Task WriteAsync(string path)
    {
        Validate();
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string temporary = Path.Combine(directory, $".gmstudio-{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, this, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private void Validate()
    {
        if (Version is not (OriginalVersion or ScaledWidgetsVersion))
            throw new InvalidDataException($"Unsupported board file version ({Version}).");
        if (Camera == null || !ValidCoordinate(Camera.X) || !ValidCoordinate(Camera.Y)
            || !double.IsFinite(Camera.Zoom) || Camera.Zoom is < 0.1 or > 5)
            throw new InvalidDataException("The saved camera view is invalid.");
        if (Objects == null)
            throw new InvalidDataException("The board has no object list.");

        var ids = new HashSet<Guid>();
        foreach (var item in Objects)
        {
            if (item == null || item.Id == Guid.Empty || !ids.Add(item.Id)
                || !ValidCoordinate(item.X) || !ValidCoordinate(item.Y)
                || !ValidCoordinate(item.Width) || !ValidCoordinate(item.Height)
                || item.Width <= 0 || item.Height <= 0 || !double.IsFinite(item.LayoutScale)
                || item.LayoutScale is < BoardObject.MinimumLayoutScale or > BoardObject.MaximumLayoutScale
                || (Version == OriginalVersion && item.LayoutScale != 1))
                throw new InvalidDataException("The board contains invalid object data.");

            if (item.Type == "textNote" && item.Text == null)
                throw new InvalidDataException("A text note is missing its text.");
            if (item.Type == "image" && (item.ImageData == null || item.ImageData.Length is <= 0 or > BoardImage.MaximumBytes))
                throw new InvalidDataException("An embedded image is missing or exceeds 20 MiB.");
            if (item.Type == "initiativeTracker" && (item.Tracker?.IsValid() != true
                || !item.FitsLayout(InitiativeTrackerObject.MinimumWidth, InitiativeTrackerObject.MinimumHeight)))
                throw new InvalidDataException("An initiative tracker contains invalid combatant data.");
            if (item.Type == "diceTray"
                && !item.FitsLayout(DiceTrayObject.MinimumWidth, DiceTrayObject.MinimumHeight))
                throw new InvalidDataException("A dice tray has invalid dimensions.");
            if (item.Type == "enemyStatBlock" && (item.Enemy?.IsValid() != true
                || !item.FitsLayout(EnemyStatBlockObject.MinimumWidth, EnemyStatBlockObject.MinimumHeight)))
                throw new InvalidDataException("An enemy stat block contains invalid data.");
            if (item.Type is not ("rectangle" or "textNote" or "image" or "initiativeTracker" or "diceTray" or "enemyStatBlock"))
                throw new InvalidDataException($"Unsupported board object type ({item.Type}).");
        }
    }

    // Keep saved coordinates within the range where grid steps remain representable.
    private static bool ValidCoordinate(double value) => Math.Abs(value) <= 1e12;
}

internal sealed record BoardCamera(double X, double Y, double Zoom);
internal sealed record BoardItem(Guid Id, string Type, double X, double Y, double Width, double Height,
    string? Text = null, byte[]? ImageData = null, bool IsLocked = false, InitiativeState? Tracker = null,
    SavedEnemy? Enemy = null, double LayoutScale = 1)
{
    internal bool FitsLayout(double width, double height) =>
        Width / LayoutScale + 1e-8 >= width && Height / LayoutScale + 1e-8 >= height;
}

internal sealed record SavedEnemy(string Name, byte[]? Portrait, EnemyProperty[] Properties)
{
    internal bool IsValid() => !string.IsNullOrWhiteSpace(Name)
        && (Portrait == null || Portrait.Length is > 0 and <= BoardImage.MaximumBytes)
        && Properties != null && Properties.All(property => property != null
            && !string.IsNullOrWhiteSpace(property.Name) && property.Value != null);

    internal EnemyStats CreateState() => new(Name, Portrait == null ? null : new BoardImage(Portrait), Properties);
}

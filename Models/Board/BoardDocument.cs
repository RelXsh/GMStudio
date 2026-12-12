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
    private const int StagesVersion = 3;
    private const int ImageCropVersion = 4;
    private const int CounterVersion = 5;
    private const int AudioVersion = 6;
    private const int MiniVersion = 7;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true
    };

    internal static BoardDocument Empty { get; } = new(OriginalVersion, new BoardCamera(0, 0, 1), []);

    internal static BoardDocument Capture(IEnumerable<BoardObject> objects, Camera2D camera)
    {
        var items = objects.Select(obj => (obj switch
        {
            RectangleObject => new BoardItem(obj.Id, "rectangle", obj.Position.X, obj.Position.Y,
                obj.Size.Width, obj.Size.Height),
            TextNoteObject note => new BoardItem(note.Id, "textNote", note.Position.X, note.Position.Y,
                note.Size.Width, note.Size.Height, note.Text),
            ImageObject image => new BoardItem(image.Id, image.IsMini ? "mini" : "image", image.Position.X, image.Position.Y,
                image.Size.Width, image.Size.Height, ImageData: image.Data, IsLocked: image.IsLocked, Crop: image.Crop),
            InitiativeTrackerObject tracker => new BoardItem(tracker.Id, "initiativeTracker", tracker.Position.X,
                tracker.Position.Y, tracker.Size.Width, tracker.Size.Height, Tracker: tracker.State),
            DiceTrayObject tray => new BoardItem(tray.Id, "diceTray", tray.Position.X, tray.Position.Y,
                tray.Size.Width, tray.Size.Height),
            EnemyStatBlockObject enemy => new BoardItem(enemy.Id, "enemyStatBlock", enemy.Position.X,
                enemy.Position.Y, enemy.Size.Width, enemy.Size.Height,
                Enemy: new SavedEnemy(enemy.State.Name, enemy.State.Portrait?.Data, enemy.State.Properties)),
            StageObject stage => new BoardItem(stage.Id, "stage", stage.Position.X, stage.Position.Y,
                stage.Size.Width, stage.Size.Height, Stage: stage.Style),
            CounterObject counter => new BoardItem(counter.Id, "counter", counter.Position.X, counter.Position.Y,
                counter.Size.Width, counter.Size.Height, Counter: counter.State),
            AudioObject audio => new BoardItem(audio.Id, "audio", audio.Position.X, audio.Position.Y,
                audio.Size.Width, audio.Size.Height, Audio: audio.Settings),
            _ => throw new InvalidDataException("The board contains an unsupported object type.")
        }) with { LayoutScale = obj.LayoutScale }).ToArray();
        int version = items.Any(item => item.Type == "mini") ? MiniVersion
            : items.Any(item => item.Audio != null) ? AudioVersion
            : items.Any(item => item.Counter != null) ? CounterVersion
            : items.Any(item => item.Crop != null) ? ImageCropVersion
            : items.Any(item => item.Stage != null) ? StagesVersion
            : items.Any(item => item.LayoutScale != 1) ? ScaledWidgetsVersion : OriginalVersion;
        return new BoardDocument(version,
            new BoardCamera(camera.Position.X, camera.Position.Y, camera.Zoom), items);
    }

    internal byte[] ToClipboardData() => JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);

    internal static BoardDocument FromClipboardData(byte[] data) =>
        JsonSerializer.Deserialize<BoardDocument>(data, JsonOptions)
        ?? throw new InvalidDataException("The clipboard does not contain any GMStudio widget data.");

    internal List<BoardObject> CreateObjects(bool assignNewIds = false)
    {
        Validate();
        var objects = new List<BoardObject>(Objects.Length);
        foreach (var item in Objects)
        {
            Guid id = assignNewIds ? Guid.NewGuid() : item.Id;
            BoardObject obj = item.Type switch
            {
                "rectangle" => new RectangleObject { Id = id },
                "textNote" => new TextNoteObject { Id = id, Text = item.Text! },
                "image" or "mini" => new ImageObject(item.ImageData!, item.Crop, item.Type == "mini") { Id = id, IsLocked = item.IsLocked },
                "initiativeTracker" => new InitiativeTrackerObject { Id = id, State = item.Tracker! },
                "diceTray" => new DiceTrayObject { Id = id },
                "enemyStatBlock" => new EnemyStatBlockObject { Id = id, State = item.Enemy!.CreateState() },
                "stage" => new StageObject { Id = id, Style = item.Stage! },
                "counter" => new CounterObject { Id = id, State = item.Counter! },
                "audio" => new AudioObject(item.Audio!) { Id = id },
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
        if (Version is < OriginalVersion or > MiniVersion)
            throw new InvalidDataException($"Unsupported board file version ({Version}).");
        if (Camera == null || !ValidCoordinate(Camera.X) || !ValidCoordinate(Camera.Y)
            || !double.IsFinite(Camera.Zoom) || Camera.Zoom is < 0.1 or > 5)
            throw new InvalidDataException("The saved camera view is invalid.");
        if (Objects == null)
            throw new InvalidDataException("The board has no object list.");

        var ids = new HashSet<Guid>();
        var stageHotkeys = new HashSet<int>();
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
            if (item.Type == "mini" && (Version < MiniVersion || item.Width != item.Height))
                throw new InvalidDataException("A mini has invalid dimensions or file version.");
            if ((item.Type is "image" or "mini") && (item.ImageData == null || item.ImageData.Length is <= 0 or > BoardImage.MaximumBytes))
                throw new InvalidDataException("An embedded image is missing or exceeds 20 MiB.");
            if (item.Crop != null && (item.Type is not ("image" or "mini") || Version < ImageCropVersion))
                throw new InvalidDataException("An image crop is stored in an unsupported format.");
            if (item.Type == "initiativeTracker" && (item.Tracker?.IsValid() != true
                || !item.FitsLayout(InitiativeTrackerObject.MinimumWidth, InitiativeTrackerObject.MinimumHeight)))
                throw new InvalidDataException("An initiative tracker contains invalid combatant data.");
            if (item.Type == "diceTray"
                && !item.FitsLayout(DiceTrayObject.MinimumWidth, DiceTrayObject.MinimumHeight))
                throw new InvalidDataException("A dice tray has invalid dimensions.");
            if (item.Type == "enemyStatBlock" && (item.Enemy?.IsValid() != true
                || !item.FitsLayout(EnemyStatBlockObject.MinimumWidth, EnemyStatBlockObject.MinimumHeight)))
                throw new InvalidDataException("An enemy stat block contains invalid data.");
            if (item.Type == "stage" && (Version < StagesVersion || item.Stage is not { } stage
                || string.IsNullOrWhiteSpace(stage.Title) || item.LayoutScale != 1
                || !item.FitsLayout(StageObject.MinimumWidth, StageObject.MinimumHeight)
                || (stage.Hotkey is int number && (number is < 1 or > 9 || !stageHotkeys.Add(number)))))
                throw new InvalidDataException("A stage has invalid data or a duplicate navigation number.");
            if (item.Type == "counter" && (Version < CounterVersion || item.Counter?.IsValid() != true
                || !item.FitsLayout(CounterObject.MinimumWidth, CounterObject.MinimumHeight)))
                throw new InvalidDataException("A counter contains invalid settings or dimensions.");
            if (item.Type == "audio" && (Version < AudioVersion || item.Audio?.IsValid() != true
                || !item.FitsLayout(AudioObject.MinimumWidth, AudioObject.MinimumHeight)))
                throw new InvalidDataException("An audio widget contains invalid settings or dimensions.");
            if (item.Type is not ("rectangle" or "textNote" or "image" or "mini" or "initiativeTracker" or "diceTray" or "enemyStatBlock" or "stage" or "counter" or "audio"))
                throw new InvalidDataException($"Unsupported board object type ({item.Type}).");
        }
    }

    // Keep saved coordinates within the range where grid steps remain representable.
    private static bool ValidCoordinate(double value) => Math.Abs(value) <= 1e12;
}

internal sealed record BoardCamera(double X, double Y, double Zoom);
internal sealed record BoardItem(Guid Id, string Type, double X, double Y, double Width, double Height,
    string? Text = null, byte[]? ImageData = null, bool IsLocked = false, InitiativeState? Tracker = null,
    SavedEnemy? Enemy = null, double LayoutScale = 1, StageStyle? Stage = null, ImageCrop? Crop = null,
    CounterState? Counter = null, AudioSettings? Audio = null)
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

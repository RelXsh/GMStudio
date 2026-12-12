using GMStudio.Models.Board;
using System.Collections.Generic;
using Avalonia;
namespace GMStudio.Models;

public class BoardScene
{
    public List<BoardObject> Objects { get; } = new();

    public BoardObject? HitTest(Point worldPoint, double stageBorderTolerance = 4)
    {
        for (int i = Objects.Count - 1; i >= 0; i--)
        {
            if (Objects[i] is ImageObject { IsMini: true } mini && mini.ContainsMini(worldPoint))
                return mini;
        }

        for (int i = Objects.Count - 1; i >= 0; i--)
        {
            if (Objects[i] is not (StageObject or ImageObject { IsMini: true }) && Objects[i].Bounds.Contains(worldPoint))
                return Objects[i];
        }

        for (int i = Objects.Count - 1; i >= 0; i--)
        {
            if (Objects[i] is StageObject stage && stage.HitBorderOrHeader(worldPoint, stageBorderTolerance))
                return stage;
        }

        return null;
    }
}

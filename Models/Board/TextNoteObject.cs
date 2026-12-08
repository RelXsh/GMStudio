using Avalonia;
using GMStudio.Models.Board;

namespace GMStudio.Models;

public sealed class TextNoteObject : BoardObject
{
    public TextNoteObject()
    {
        Size = new Size(240, 160);
    }

    public string Text { get; set; } = string.Empty;
}

using System.Text;
using Sezryn.Analysis;
using Sezryn.Analysis.Projects;

namespace Sezryn.Editor;

/// <summary>Bir tab: öz redaktoru (undo, kursor, sürüşmə), faylı və analiz nəticəsi.</summary>
public sealed class Document
{
    static int _untitled;
    readonly string _untitledName = $"Adsız {++_untitled}";

    string _newline = "\r\n", _stamp = "";
    bool _bom;
    Lang _lang;

    public CodeEditor Editor { get; } = new();
    public string? FilePath { get; private set; }
    public string Saved { get; private set; } = "";
    public string Text { get; private set; } = "";
    public bool Dirty { get; private set; }
    public ProjectInfo? Project { get; set; }
    /// <summary>null: analiz hələ bitməyib.</summary>
    public List<Problem>? Found { get; set; }
    public CancellationTokenSource? Work { get; set; }
    /// <summary>SQL sənədinin server bağlantısı və son icra nəticəsi.</summary>
    public Analysis.Sql.SqlSession? Sql { get; set; }
    public Analysis.Sql.SqlBatchResult? LastResult { get; set; }
    /// <summary>Proqramdaxili icra: kernel, çıxış və notebook görünüşü.</summary>
    public Execution.IKernel? Kernel { get; set; }
    public Execution.OutputView Output { get; } = new();
    public bool Notebook { get; set; }
    public NotebookView? NotebookView { get; set; }
    public CancellationTokenSource? Running { get; set; }

    public string Name => FilePath == null ? _untitledName : Path.GetFileName(FilePath);
    public string Extension => Languages.Get(Language).Extensions[0];

    public Lang Language
    {
        get => _lang;
        set
        {
            if (_lang != value) { Kernel?.Dispose(); Kernel = null; }
            _lang = value;
            Editor.SetLanguage(value);
        }
    }

    public Document()
    {
        // abunə MainWindow-dan əvvəldir: orada Text artıq təzədir
        Editor.Edited += () =>
        {
            Text = Editor.Box.Text;
            Found = null;
            Refresh();
        };
        Editor.Completions = (text, at, explicitly, ct) => Analysis.Completion.Completer.Complete(text, Language, FilePath, at, explicitly, ct, Sql);
    }

    void Refresh()
    {
        Dirty = Text != Saved;
        if (FilePath != null) Workspace.SetOpen(FilePath, Dirty ? Text : null);
    }

    public static Document Open(string path)
    {
        path = Path.GetFullPath(path);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (Languages.ForExtension(path) is not { } lang)
            throw new NotSupportedException($"“{extension}” faylı dəstəklənmir. Dəstəklənənlər: {string.Join(", ", Languages.All.Select(l => l.Name))}");
        var read = Read(path);
        var doc = new Document { FilePath = path, Language = lang };
        doc.Load(read);
        // "Geri al" faylı boş vəziyyətə qaytarmasın
        doc.Editor.ClearUndo();
        return doc;
    }

    static (string Text, bool Bom, string Newline, string Stamp) Read(string path)
    {
        var stamp = SafePath.Stamp(path);
        var bytes = File.ReadAllBytes(path);
        var skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes, skip, bytes.Length - skip); }
        catch (DecoderFallbackException) { throw new InvalidDataException("Fayl UTF-8 deyil. Korlanmasın deyə açılmadı."); }
        var newline = text.Contains("\r\n") || !text.Contains('\n') ? "\r\n" : "\n";
        return (text.Replace("\r\n", "\n").Replace("\n", "\r\n"), skip > 0, newline, stamp);
    }

    void Load((string Text, bool Bom, string Newline, string Stamp) read)
    {
        (Saved, _bom, _newline, _stamp) = read;
        Text = Saved;
        Editor.Box.Text = Saved;
        Refresh();
    }

    public bool ChangedOnDisk => FilePath != null && SafePath.Stamp(FilePath) != _stamp;

    /// <summary>Kənarda dəyişən və burada toxunulmamış faylı yeniləyir.</summary>
    public bool ReloadIfClean()
    {
        if (Dirty || !ChangedOnDisk || !File.Exists(FilePath)) return false;
        try
        {
            var read = Read(FilePath!);
            if (read.Text == Saved) { _stamp = read.Stamp; return false; }
            var caret = Editor.Box.CaretIndex;
            Load(read);
            Editor.Box.CaretIndex = Math.Min(caret, Saved.Length);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    public void Save(string path)
    {
        path = Path.GetFullPath(path);
        File.WriteAllText(path, Text.Replace("\r\n", "\n").Replace("\n", _newline), new UTF8Encoding(_bom));
        if (FilePath != null) Workspace.SetOpen(FilePath, null);
        if (!string.Equals(FilePath, path, StringComparison.OrdinalIgnoreCase))
        {
            Project = null;
            if (Languages.ForExtension(path) is { } lang && lang != Language) Language = lang;
        }
        FilePath = path;
        Saved = Text;
        _stamp = SafePath.Stamp(path);
        Refresh();
        Workspace.Invalidate();
    }

    public void Close()
    {
        Work?.Cancel();
        Sql?.Dispose();
        Running?.Cancel();
        Kernel?.Dispose();
        Editor.ClosePopups();
        if (FilePath != null) Workspace.SetOpen(FilePath, null);
    }
}

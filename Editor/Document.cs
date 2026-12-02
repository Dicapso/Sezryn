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
    Encoding _encoding = TextFile.Utf8(false);
    Lang _lang;

    public CodeEditor Editor { get; } = new();
    public string? FilePath { get; private set; }
    public string Saved { get; private set; } = "";
    /// <summary>AvalonEdit mətni dəyişənə qədər keşləyir: oxumayan olmasa, yazarkən böyük sətir yaradılmır.</summary>
    public string Text => Editor.Box.Text;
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
    /// <summary>Status sətri üçün: "UTF-8 · CRLF".</summary>
    public string Format => $"{TextFile.Name(_encoding)} · {(_newline == "\n" ? "LF" : "CRLF")}";

    /// <summary>Mətn faylın kodlaşdırmasında yazıla bilmirsə, növbəti saxlama UTF-8 olacaq.</summary>
    public void UseUtf8() => _encoding = TextFile.Utf8(false);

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
        _sync.Tick += (_, _) => { _sync.Stop(); SyncWorkspace(); };
        Editor.Edited += () =>
        {
            Found = null;
            Refresh(false);
        };
        Editor.Completions = (text, at, explicitly, ct) => Analysis.Completion.Completer.Complete(text, Language, FilePath, at, explicitly, ct, Sql);
    }

    /// <summary>Layihənin digər faylları bu faylın saxlanmamış mətnini görsün (yazarkən hər hərfdə yox).</summary>
    readonly System.Windows.Threading.DispatcherTimer _sync = new() { Interval = TimeSpan.FromMilliseconds(250) };

    void Refresh(bool now = true)
    {
        // uzunluq fərqlidirsə mətni müqayisə etməyə (və yaratmağa) ehtiyac yoxdur
        Dirty = Editor.Box.Document.TextLength != Saved.Length || Text != Saved;
        _sync.Stop();
        if (now) SyncWorkspace(); else _sync.Start();
    }

    void SyncWorkspace()
    {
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

    static (string Text, Encoding Encoding, string Newline, string Stamp) Read(string path)
    {
        var stamp = SafePath.Stamp(path);
        var (text, encoding) = TextFile.Decode(File.ReadAllBytes(path));
        var newline = text.Contains("\r\n") || !text.Contains('\n') ? "\r\n" : "\n";
        return (text.Replace("\r\n", "\n").Replace("\n", "\r\n"), encoding, newline, stamp);
    }

    void Load((string Text, Encoding Encoding, string Newline, string Stamp) read)
    {
        (Saved, _encoding, _newline, _stamp) = read;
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
        // EncoderFallbackException: mətn bu kodlaşdırmada yazıla bilmir, fayla toxunulmur
        File.WriteAllBytes(path, TextFile.Encode(Text.Replace("\r\n", "\n").Replace("\n", _newline), _encoding));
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
        _sync.Stop();
        if (FilePath != null) Workspace.SetOpen(FilePath, null);
    }
}

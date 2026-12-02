using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Sezryn.Analysis;
using Sezryn.Execution;

namespace Sezryn.Editor;

/// <summary>
/// Jupyter kimi: fayl "# %%" (SQL-də "-- %%", C#/JS-də "// %%") sətirləri ilə xanalara bölünür.
/// Fayl adi mətn olaraq qalır (VS Code/Jupyter "percent" formatı); hər xananın çıxışı altında görünür.
/// </summary>
public sealed class NotebookView : DockPanel
{
    public sealed class Cell
    {
        public required CodeEditor Editor { get; init; }
        public required OutputView Output { get; init; }
        public required Border View { get; init; }
        public required TextBlock Counter { get; init; }
        public string Title { get; set; } = "";
        /// <summary>Xanadan sonrakı boş sətirlər: fayl olduğu kimi qalsın.</summary>
        public string Trail { get; set; } = "\r\n\r\n";
        public bool Marked { get; set; }
        public int Start { get; set; }   // birləşdirilmiş mətndə məzmunun başlanğıcı
    }

    static readonly Regex MarkerLine = new(@"^[ \t]*(#|//|--)[ \t]*%%(.*)$", RegexOptions.Multiline);

    readonly Document _doc;
    readonly StackPanel _cells = new();
    readonly ScrollViewer _scroll;
    bool _syncing;
    int _runs;

    public List<Cell> Cells { get; } = new();
    public Cell? Focused { get; private set; }
    public event Action<Cell, bool>? RunRequested;   // bool: sonrakı xanaya keç
    public event Action? RunAllRequested;
    public event Action? RestartRequested;
    public event Action<CodeEditor>? EditorFocused;

    public static string Marker(Lang lang) => lang switch { Lang.Sql => "-- %%", Lang.Python or Lang.PowerShell => "# %%", _ => "// %%" };
    public static bool Supported(Lang lang) => lang is Lang.Python or Lang.JavaScript or Lang.PowerShell or Lang.CSharp or Lang.Sql;

    public NotebookView(Document doc)
    {
        _doc = doc;
        Background = Theme.Back;
        var bar = new WrapPanel { Margin = new Thickness(8, 6, 8, 6) };
        void Add(string text, string tip, Action action)
        {
            var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 5, 0), Focusable = false };
            b.Click += (_, _) => action();
            bar.Children.Add(b);
        }
        Add("+ Xana", "Fokusdakı xanadan sonra yeni xana", () => AddCell(Focused == null ? Cells.Count : Cells.IndexOf(Focused) + 1, ""));
        Add("▶▶ Hamısını işlət", "Xanaları ardıcıl işlədir", () => RunAllRequested?.Invoke());
        Add("↻ Kernel-i sıfırla", "Dəyişənlər silinir", () => RestartRequested?.Invoke());
        Add("Çıxışları təmizlə", "", () => { foreach (var c in Cells) { c.Output.Clear(); c.Counter.Text = "[ ]"; } });
        bar.Children.Add(new TextBlock
        {
            Text = "Shift+Enter: işlət və keç   Ctrl+Enter: işlət   Ctrl+Shift+B: xana əlavə et", Foreground = Theme.Muted,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
        });
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        _scroll = new ScrollViewer { Content = _cells, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8, 0, 8, 40) };
        Children.Add(_scroll);
        Load(doc.Text);
    }

    /// <summary>Mətndən xanaları qurur (fayl açılanda və ya kənarda dəyişəndə).</summary>
    public void Load(string text)
    {
        _syncing = true;
        Cells.Clear();
        _cells.Children.Clear();
        var matches = MarkerLine.Matches(text);
        var pieces = new List<(string Title, string Body, string Trail, bool Marked)>();
        var position = 0;
        var title = "";
        var marked = false;
        foreach (Match m in matches)
        {
            var body = text[position..m.Index];
            if (pieces.Count > 0 || marked || body.Trim().Length > 0) pieces.Add((title, Body(body), body[Body(body).Length..], marked));
            title = m.Groups[2].Value.TrimEnd('\r').Trim();
            marked = true;
            position = m.Index + m.Length;
            if (position < text.Length && text[position] == '\r') position++;
            if (position < text.Length && text[position] == '\n') position++;
        }
        var rest = text[position..];
        pieces.Add((title, Body(rest), rest[Body(rest).Length..], marked));
        foreach (var piece in pieces)
        {
            var cell = AddCell(Cells.Count, piece.Body, piece.Title, focus: false);
            cell.Trail = piece.Trail;
            cell.Marked = piece.Marked;
        }
        _syncing = false;
        Sync(false);
    }

    static string Body(string body) => body.TrimEnd('\r', '\n', ' ', '\t');

    Cell AddCell(int index, string text, string title = "", bool focus = true)
    {
        var editor = new CodeEditor { Margin = new Thickness(0), AllowMinimap = false };
        editor.SetLanguage(_doc.Language);
        editor.Box.Text = text;
        editor.ClearUndo();
        editor.Box.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        var output = new OutputView();
        var counter = new TextBlock { Text = "[ ]", Foreground = Theme.Muted, FontFamily = new System.Windows.Media.FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) };
        var run = new Button { Content = "▶", ToolTip = "İşlət (Ctrl+Enter)", Padding = new Thickness(8, 1, 8, 1), Focusable = false };
        var remove = new Button { Content = "✕", ToolTip = "Xananı sil", Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(4, 0, 0, 0), Focusable = false };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
        header.Children.Add(run);
        header.Children.Add(counter);
        DockPanel.SetDock(remove, Dock.Right);
        header.Children.Add(remove);
        header.Children.Add(new TextBlock { Text = title, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center });

        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(new Border { Child = editor, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) });
        body.Children.Add(output);
        var view = new Border { Child = body, Padding = new Thickness(6), Margin = new Thickness(0, 6, 0, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2, 0, 0, 0), BorderBrush = Theme.Panel };

        var cell = new Cell { Editor = editor, Output = output, View = view, Counter = counter, Title = title };
        Cells.Insert(index, cell);
        _cells.Children.Insert(index, view);

        run.Click += (_, _) => RunRequested?.Invoke(cell, false);
        remove.Click += (_, _) => RemoveCell(cell);
        editor.Edited += () => { Fit(cell); Sync(true); };
        editor.Box.GotKeyboardFocus += (_, _) =>
        {
            if (Focused != null) Focused.View.BorderBrush = Theme.Panel;
            Focused = cell;
            view.BorderBrush = Theme.Accent;
            EditorFocused?.Invoke(editor);
        };
        editor.Box.PreviewKeyDown += (_, e) =>
        {
            var mods = Keyboard.Modifiers;
            if (e.Key == Key.Enter && mods == ModifierKeys.Shift) { RunRequested?.Invoke(cell, true); e.Handled = true; }
            else if (e.Key == Key.Enter && mods == ModifierKeys.Control) { RunRequested?.Invoke(cell, false); e.Handled = true; }
            else if (e.Key == Key.B && mods == (ModifierKeys.Control | ModifierKeys.Shift)) { AddCell(Cells.IndexOf(cell) + 1, ""); e.Handled = true; }
        };
        // xana öz hündürlüyündədir: təkər bütün notebook-u sürüşdürsün
        editor.Box.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control) return;
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - e.Delta);
            e.Handled = true;
        };
        editor.Completions = (text, at, explicitly, ct) => Complete(cell, text, at, explicitly, ct);
        Fit(cell);
        if (focus)
        {
            Sync(true);
            Dispatcher.BeginInvoke(() => { editor.Box.Focus(); view.BringIntoView(); }, System.Windows.Threading.DispatcherPriority.Background);
        }
        return cell;
    }

    void RemoveCell(Cell cell)
    {
        if (Cells.Count == 1) { cell.Editor.Box.Clear(); return; }
        var index = Cells.IndexOf(cell);
        Cells.RemoveAt(index);
        _cells.Children.Remove(cell.View);
        if (Focused == cell) Focused = null;
        Sync(true);
        Cells[Math.Min(index, Cells.Count - 1)].Editor.Box.Focus();
    }

    /// <summary>Növbəti xananı fokusla, yoxdursa yarat (Shift+Enter).</summary>
    public void Next(Cell cell)
    {
        var index = Cells.IndexOf(cell);
        if (index + 1 < Cells.Count) Cells[index + 1].Editor.Box.Focus();
        else AddCell(index + 1, "");
    }

    static void Fit(Cell cell)
    {
        var box = cell.Editor.Box;
        var lines = Math.Max(2, box.Text.Count(c => c == '\n') + 1);
        cell.Editor.Height = Math.Min(900, lines * box.FontSize * 1.2 + 34);
    }

    /// <summary>Xanaları sənədin mətninə yığır: fayl adi mətn olaraq saxlanır.</summary>
    void Sync(bool edited)
    {
        if (_syncing) return;
        var marker = Marker(_doc.Language);
        var text = new StringBuilder();
        for (var i = 0; i < Cells.Count; i++)
        {
            var c = Cells[i];
            if (c.Marked || i > 0) text.Append(marker).Append(c.Title.Length > 0 ? " " + c.Title : "").Append("\r\n");
            c.Start = text.Length;
            text.Append(c.Editor.Box.Text);
            // son xanadan sonra faylın öz sonluğu, aralarda ən azı bir sətir sonu
            text.Append(i < Cells.Count - 1 && !c.Trail.Contains('\n') ? "\r\n\r\n" : c.Trail);
        }
        if (!edited) return;
        _syncing = true;
        _doc.Editor.Box.Text = text.ToString();
        _syncing = false;
    }

    public bool Syncing => _syncing;

    /// <summary>Bütün sənədin analizini xanalara paylayır.</summary>
    public void SetProblems(List<Problem> found)
    {
        Sync(false);
        foreach (var cell in Cells)
        {
            int from = cell.Start, to = cell.Start + cell.Editor.Box.Text.Length;
            var own = found.Where(p => p.Start >= from && p.Start <= to).Select(p => p with
            {
                Start = p.Start - from,
                Fixes = p.Fixes.Where(f => f.Edits.All(e => e.Start >= from && e.Start + e.Length <= to))
                    .Select(f => f with { Edits = f.Edits.Select(e => e with { Start = e.Start - from }).ToArray() }).ToList(),
            }).ToList();
            cell.Editor.SetProblems(own);
        }
    }

    Task<Analysis.Completion.CompletionList?> Complete(Cell cell, string cellText, int at, bool explicitly, CancellationToken ct)
    {
        Sync(false);
        var full = _doc.Text;
        var offset = cell.Start;
        return _doc.Editor.Completions!(full, offset + at, explicitly, ct).ContinueWith(t =>
        {
            if (t.Result is not { } list) return null;
            // using xananın xaricinə yazılardı
            var items = list.Items.Where(i => i.Namespace == null).ToList();
            return new Analysis.Completion.CompletionList(list.Start - offset, items);
        }, ct, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    public void MarkRun(Cell cell, bool running)
    {
        if (running) cell.Counter.Text = "[*]";
        else cell.Counter.Text = $"[{++_runs}]";
    }
}

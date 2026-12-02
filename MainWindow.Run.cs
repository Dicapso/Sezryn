using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Sezryn.Analysis;
using Sezryn.Analysis.Sql;
using Sezryn.Editor;
using Sezryn.Execution;

namespace Sezryn;

/// <summary>
/// İcra proqramın içindədir: F5 bütün fayl, Ctrl+Enter seçilmiş hissə və ya xana, notebook-da Shift+Enter.
/// Xarici konsol yalnız Ctrl+F5 ilə (klaviaturadan giriş istəyən proqramlar üçün).
/// </summary>
public sealed partial class MainWindow
{
    readonly ToggleButton _notebook = new() { Content = "▦ Notebook", ToolTip = "Jupyter kimi xanalar (# %%)", Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(0, 0, 5, 0), Focusable = false };
    readonly Button _halt = new() { Content = "■ Dayandır", ToolTip = "İcranı dayandır", Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(0, 0, 5, 0), Focusable = false, IsEnabled = false };

    void BuildRunBar(Panel bar)
    {
        bar.Children.Add(_notebook);
        bar.Children.Add(_halt);
        _notebook.Click += (_, _) => SetNotebook(Current, _notebook.IsChecked == true);
        _halt.Click += (_, _) => Halt(Current);
    }

    void ShowRunBar()
    {
        _notebook.Visibility = NotebookView.Supported(Current.Language) ? Visibility.Visible : Visibility.Collapsed;
        _notebook.IsChecked = Current.Notebook;
        _halt.IsEnabled = Current.Running != null;
        Results.SetOutput(Current.Output);
    }

    void SetNotebook(Document doc, bool on)
    {
        if (on && !NotebookView.Supported(doc.Language)) return;
        doc.Notebook = on;
        if (on && doc.NotebookView == null)
        {
            var view = new NotebookView(doc);
            doc.NotebookView = view;
            _editors.Children.Add(view);
            view.RunRequested += (cell, next) => _ = RunCell(doc, cell, next);
            view.RunAllRequested += () => _ = RunAllCells(doc);
            view.RestartRequested += () =>
            {
                doc.Kernel?.Restart();
                Tell("Kernel sıfırlandı: dəyişənlər silindi", Theme.Muted);
            };
            view.EditorFocused += editor => Finder.Attach(editor);
            // F8 və ya kənar dəyişiklik əsas mətni dəyişəndə xanalar yenilənir
            doc.Editor.Edited += () =>
            {
                if (doc.Notebook && !view.Syncing) view.Load(doc.Text);
            };
        }
        else if (on) doc.NotebookView!.Load(doc.Text);
        ShowEditors();
        Schedule();
    }

    void ShowEditors()
    {
        foreach (var d in Documents)
        {
            var active = d == Current;
            d.Editor.Visibility = active && !d.Notebook ? Visibility.Visible : Visibility.Collapsed;
            if (d.NotebookView != null) d.NotebookView.Visibility = active && d.Notebook ? Visibility.Visible : Visibility.Collapsed;
        }
        ShowRunBar();
        if (Current.Notebook) (Current.NotebookView!.Focused ?? Current.NotebookView.Cells.FirstOrDefault())?.Editor.Box.Focus();
        else Current.Editor.Box.Focus();
        Finder.Attach(Current.Notebook ? Current.NotebookView!.Focused?.Editor : Current.Editor);
    }

    /// <summary>F5: bütün fayl, yeni kernel ilə (skript kimi).</summary>
    async Task RunAll(Document doc)
    {
        if (doc.Notebook) { await RunAllCells(doc); return; }
        var box = doc.Editor.Box;
        if (box.SelectionLength > 0) { await RunPart(doc); return; }
        await Execute(doc, doc.Text, "bütün fayl", restart: true);
    }

    /// <summary>Ctrl+Enter: seçilmiş hissə; yoxdursa kursorun xanası (# %%); SQL-də boş sətirlə ayrılmış blok; yoxdursa bütün fayl.</summary>
    async Task RunPart(Document doc)
    {
        if (doc.Notebook)
        {
            if (doc.NotebookView!.Focused is { } focused) await RunCell(doc, focused, false);
            return;
        }
        var box = doc.Editor.Box;
        var text = doc.Text;
        string code;
        int from;
        if (box.SelectionLength > 0) { code = box.SelectedText; from = box.SelectionStart; }
        else
        {
            (from, var to) = Block(text, box.CaretIndex, doc.Language);
            code = text[from..to];
        }
        if (code.Trim().Length == 0) { Tell("İşə salınacaq kod yoxdur", Theme.Warning); return; }
        int first = Engine.LineAt(text, from), last = Engine.LineAt(text, from + code.TrimEnd().Length);
        await Execute(doc, code, first == last ? $"sətir {first}" : $"sətir {first}–{last}", restart: false);
    }

    static readonly Regex Marker = new(@"^[ \t]*(#|//|--)[ \t]*%%", RegexOptions.Multiline);

    static (int From, int To) Block(string text, int caret, Lang lang)
    {
        var markers = Marker.Matches(text).Select(m => m.Index).ToList();
        if (markers.Count > 0)
        {
            var from = markers.LastOrDefault(m => m <= caret, 0);
            if (from > 0 || (markers[0] == 0 && caret >= 0)) from = text.IndexOf('\n', from) + 1;
            var to = markers.FirstOrDefault(m => m > caret, text.Length);
            return (Math.Min(from, to), to);
        }
        if (lang != Lang.Sql) return (0, text.Length);
        // SQL: kursorun olduğu blok (boş sətirlər arası)
        var blank = new Regex(@"\n[ \t]*\r?\n");
        var start = 0;
        var end = text.Length;
        foreach (Match m in blank.Matches(text))
        {
            if (m.Index + m.Length <= caret) start = m.Index + m.Length;
            else if (m.Index >= caret) { end = m.Index; break; }
        }
        return (start, end);
    }

    async Task Execute(Document doc, string code, string what, bool restart)
    {
        var lang = doc.Language;
        if (lang is Lang.Html or Lang.Xml or Lang.Css or Lang.Json)
        {
            Tell(Runner.Run(doc.Text, lang, doc.FilePath, doc.Project, !doc.Dirty && !doc.ChangedOnDisk), Theme.Muted);
            return;
        }
        if (lang == Lang.CSharp && doc.Project != null)
        {
            // layihə öz build-i ilə: ayrıca konsolda
            Run();
            return;
        }
        if (lang == Lang.Sql && !await PrepareSql(doc, code)) return;

        var kernel = doc.Kernel ??= Kernels.For(lang, doc.FilePath, () => doc.Sql);
        if (kernel == null) return;
        if (restart && kernel.Stateful && lang != Lang.Sql) kernel.Restart();
        if (restart) doc.Output.Clear();
        doc.Output.Header($"▶ {DateTime.Now:HH:mm:ss}  {what}{(restart && kernel.Stateful && lang != Lang.Sql ? "  (yeni kernel)" : "")}");
        Results.Show(ResultsPanel.Page.Output);
        await Go(doc, kernel, new[] { new CellRun(code, 1, doc.Output) });
    }

    async Task<bool> PrepareSql(Document doc, string code)
    {
        if (doc.Sql == null && !await ConnectSql(doc)) return false;
        var risks = SqlAnalyzer.Risks(code);
        if (risks.Count > 0 && Ask($"Bu sorğu {doc.Sql!.Profile.Title} üzərində dəyişiklik edəcək:\n\n• {string.Join("\n• ", risks)}\n\nİcra edilsin?",
                MessageBoxButton.YesNo, "Təsdiq lazımdır") != MessageBoxResult.Yes)
        {
            Tell("İcra ləğv edildi", Theme.Muted);
            return false;
        }
        return true;
    }

    async Task RunCell(Document doc, NotebookView.Cell cell, bool next)
    {
        var view = doc.NotebookView!;
        if (doc.Language == Lang.Sql && !await PrepareSql(doc, cell.Editor.Box.Text)) return;
        var kernel = doc.Kernel ??= Kernels.For(doc.Language, doc.FilePath, () => doc.Sql);
        if (kernel == null) return;
        if (next) view.Next(cell);

        // C# dəyişən saxlamır: bu xanaya qədər hamısı yenidən icra olunur
        var index = view.Cells.IndexOf(cell);
        var targets = kernel.Stateful ? new[] { cell } : view.Cells.Take(index + 1).ToArray();
        foreach (var c in targets) { c.Output.Clear(); view.MarkRun(c, true); }
        var runs = targets.Select(c => new CellRun(c.Editor.Box.Text, view.Cells.IndexOf(c) + 1, c.Output)).ToList();
        await Go(doc, kernel, runs);
        foreach (var c in targets) view.MarkRun(c, false);
    }

    async Task RunAllCells(Document doc)
    {
        var view = doc.NotebookView!;
        var kernel = doc.Kernel ??= Kernels.For(doc.Language, doc.FilePath, () => doc.Sql);
        if (kernel == null) return;
        if (doc.Language == Lang.Sql && !await PrepareSql(doc, doc.Text)) return;
        if (doc.Language != Lang.Sql) kernel.Restart();
        foreach (var c in view.Cells) { c.Output.Clear(); view.MarkRun(c, true); }
        var runs = view.Cells.Select((c, i) => new CellRun(c.Editor.Box.Text, i + 1, c.Output)).ToList();
        if (kernel.Stateful)
        {
            foreach (var run in runs)
            {
                if (doc.Running is { IsCancellationRequested: true }) break;
                await Go(doc, kernel, new[] { run });
                view.MarkRun(view.Cells[run.Number - 1], false);
            }
        }
        else
        {
            await Go(doc, kernel, runs);
            foreach (var c in view.Cells) view.MarkRun(c, false);
        }
    }

    async Task Go(Document doc, IKernel kernel, IReadOnlyList<CellRun> runs)
    {
        var cancel = doc.Running = new CancellationTokenSource();
        if (doc == Current) _halt.IsEnabled = true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Tell("İcra olunur…", Theme.Muted);
        try
        {
            await kernel.Run(runs, cancel.Token);
            if (kernel is SqlKernel sql) doc.LastResult = sql.Last;
            if (doc == Current) Tell($"✓ İcra bitdi ({clock.ElapsedMilliseconds} ms). Nəticə aşağıda, “Çıxış” bölməsindədir.", Theme.Good);
            if (doc.Language == Lang.Sql && doc.Sql != null && runs.Any(r => SqlAnalyzer.Risks(r.Code).Count > 0 || r.Code.Contains("CREATE", StringComparison.OrdinalIgnoreCase)))
                await doc.Sql.LoadSchema(CancellationToken.None);
        }
        catch (Exception e) when (e is InvalidOperationException or Microsoft.Data.SqlClient.SqlException or System.ComponentModel.Win32Exception or IOException)
        {
            runs[^1].Output.Write(OutputKind.Error, e.Message + "\n");
            Tell("İcra alınmadı: " + e.Message, Theme.Error);
        }
        catch (OperationCanceledException) { runs[^1].Output.Write(OutputKind.Error, "Dayandırıldı.\n"); }
        finally
        {
            if (doc.Running == cancel) doc.Running = null;
            if (doc == Current) _halt.IsEnabled = doc.Running != null;
        }
    }

    void Halt(Document doc)
    {
        doc.Running?.Cancel();
        doc.Kernel?.Stop();
        Tell("Dayandırıldı", Theme.Warning);
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Sezryn.Analysis;
using Sezryn.Analysis.Projects;
using Sezryn.Editor;
using Microsoft.Win32;

namespace Sezryn;

public sealed partial class MainWindow : Window
{
    public List<Document> Documents { get; } = new();
    public Document Current { get; private set; } = null!;
    public CodeEditor Editor => Current.Editor;
    public SearchBar Finder { get; } = new();

    readonly TabStrip _tabs = new();
    readonly Grid _editors = new();
    readonly ComboBox _langs = new() { Width = 120, Margin = new Thickness(12, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
    readonly ListBox _list = new() { Background = Theme.Panel, BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
    readonly TextBlock _status = new() { Margin = new Thickness(10, 5, 10, 5), Foreground = Theme.Muted };
    readonly TextBlock _format = new() { Margin = new Thickness(10, 5, 6, 5), Foreground = Theme.Muted, ToolTip = "Faylın kodlaşdırması və sətir sonu; saxlayanda eyni qalır" };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    readonly Border _notice = new();
    readonly TextBlock _noticeText = new();
    /// <summary>Yazı dayanandan 2 saniyə sonra sessiya (saxlanmamış mətnlə) diskə yazılır.</summary>
    readonly DispatcherTimer _backup = new() { Interval = TimeSpan.FromSeconds(2) };
    bool _syncing, _asking;

    public MainWindow(params string[] files)
    {
        Title = Brand.Product;
        Resources.MergedDictionaries.Add(Theme.LoadStyles());
        SourceInitialized += (_, _) => Theme.DarkTitleBar(this);
        Icon = Brand.Load("sezryn.ico");
        Width = 1100; Height = 760; MinWidth = 820; MinHeight = 420;
        Background = Theme.Panel;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(8) };
        void Bind(Key key, ModifierKeys mods, Action action)
        {
            var command = new RoutedCommand();
            CommandBindings.Add(new CommandBinding(command, (_, _) => action()));
            InputBindings.Add(new KeyBinding(command, key, mods));
        }
        Button Add(string label, string keys, Action action, bool accent = false)
        {
            var button = new Button
            {
                Content = label, ToolTip = keys, Focusable = false,
                Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(0, 0, 5, 0), BorderThickness = new Thickness(0),
                Background = accent ? Theme.Primary : Theme.Button, Foreground = accent ? Theme.OnPrimary : Theme.Text,
            };
            button.Click += (_, _) => action();
            bar.Children.Add(button);
            return button;
        }

        Add("Yeni", "Ctrl+N / Ctrl+T", New);
        Add("Aç", "Ctrl+O", OpenDialog);
        Button? recent = null;
        recent = Add("Son ▾", "Son açılan fayllar", () => ShowRecent(recent!));
        Add("Saxla", "Ctrl+S", () => Save(Current));
        Add("Fərqli saxla", "Ctrl+Shift+S", () => Save(Current, true));
        Add("Hamısını saxla", "Ctrl+Alt+S", SaveAll);
        Add("Axtar", "Ctrl+F; əvəzləmə Ctrl+H", () => Finder.Open(true));
        Add("Hamısını düzəlt", "F8", FixAll, true);
        Add("▶ İşə sal", "F5: bütün fayl\nCtrl+Enter: seçilmiş hissə və ya xana\nCtrl+F5: xarici konsolda", () => _ = RunAll(Current));
        Bind(Key.N, ModifierKeys.Control, New);
        Bind(Key.O, ModifierKeys.Control, OpenDialog);
        Bind(Key.S, ModifierKeys.Control, () => Save(Current));
        Bind(Key.S, ModifierKeys.Control | ModifierKeys.Shift, () => Save(Current, true));
        Bind(Key.S, ModifierKeys.Control | ModifierKeys.Alt, SaveAll);
        Bind(Key.F8, ModifierKeys.None, FixAll);
        Bind(Key.F5, ModifierKeys.None, () => _ = RunAll(Current));
        Bind(Key.F5, ModifierKeys.Control, Run);
        Bind(Key.OemComma, ModifierKeys.Control, OpenSettings);
        foreach (var info in Languages.All) _langs.Items.Add(info.Name);
        bar.Children.Add(_langs);
        BuildRunBar(bar);
        BuildSqlBar(bar);
        Add("⚙", "Parametrlər (Ctrl+,)", OpenSettings);

        var top = new DockPanel();
        var brand = Brand.Header();
        DockPanel.SetDock(brand, Dock.Right);
        top.Children.Add(brand);
        top.Children.Add(bar);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        DockPanel.SetDock(_tabs, Dock.Top);
        root.Children.Add(_tabs);
        var notice = BuildNotice();
        DockPanel.SetDock(notice, Dock.Top);
        root.Children.Add(notice);
        DockPanel.SetDock(Finder, Dock.Top);
        root.Children.Add(Finder);
        var bottom = new DockPanel();
        var maker = Brand.Maker();
        DockPanel.SetDock(maker, Dock.Right);
        bottom.Children.Add(maker);
        DockPanel.SetDock(_format, Dock.Right);
        bottom.Children.Add(_format);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition());
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(200) });
        var splitter = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, Background = Theme.Button };
        Grid.SetRow(splitter, 1);
        Results = new ResultsPanel(_list);
        Grid.SetRow(Results, 2);
        body.Children.Add(_editors);
        body.Children.Add(splitter);
        body.Children.Add(Results);
        root.Children.Add(body);
        Content = root;

        _tabs.Selected += Select;
        _tabs.CloseRequested += doc => CloseTab(doc);
        _langs.SelectionChanged += (_, _) =>
        {
            if (_syncing || _langs.SelectedIndex < 0) return;
            Current.Language = (Lang)_langs.SelectedIndex;
            Current.Project = null;
            if (Current.Notebook && !NotebookView.Supported(Current.Language)) SetNotebook(Current, false);
            ShowSqlBar();
            ShowRunBar();
            Schedule();
        };
        _timer.Tick += async (_, _) => await Analyze();

        PreviewKeyDown += OnShortcut;
        LocationChanged += (_, _) => Editor.ClosePopups();
        SizeChanged += (_, _) => { if (IsLoaded) Editor.ClosePopups(); };
        Deactivated += (_, _) => Editor.ClosePopups();
        Activated += (_, _) => Returned();
        Closing += (_, e) =>
        {
            e.Cancel = !ConfirmAll();
            if (!e.Cancel) SaveSession(true);
        };
        _backup.Tick += (_, _) =>
        {
            _backup.Stop();
            SaveSession(false);
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _backup.Stop();
            foreach (var doc in Documents) doc.Close();
            ScriptWorker.StopAll();
        };
        Loaded += (_, _) =>
        {
            RestoreSession();
            Open(files);
            Editor.Box.Focus();
            Schedule();
            // ilk yazıda gecikmə olmasın deyə Roslyn əvvəlcədən yüklənir
            _ = Engine.Analyze("System.Console.Write(1);", Lang.CSharp);
            _ = Analysis.Completion.Completer.Complete("Con", Lang.CSharp, null, 3, false, CancellationToken.None);
        };

        Insert(new Document());
    }

    void OnShortcut(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        switch (e.Key)
        {
            case Key.T when mods == ModifierKeys.Control: New(); break;
            case Key.Enter when mods == ModifierKeys.Control: _ = RunPart(Current); break;
            case Key.W when mods == ModifierKeys.Control:
            case Key.F4 when mods == ModifierKeys.Control: CloseTab(Current); break;
            case Key.F when mods == ModifierKeys.Control: Finder.Open(false); break;
            case Key.H when mods == ModifierKeys.Control: Finder.Open(true); break;
            case Key.F3 when mods == ModifierKeys.None: Finder.Next(1); break;
            case Key.F3 when mods == ModifierKeys.Shift: Finder.Next(-1); break;
            case Key.Tab when mods == ModifierKeys.Control: Cycle(1); break;
            case Key.Tab when mods == (ModifierKeys.Control | ModifierKeys.Shift): Cycle(-1); break;
            case Key.Escape when Finder.IsOpen && !Editor.HasPopup: Finder.Close(); break;
            default: return;
        }
        e.Handled = true;
    }

    void Insert(Document doc)
    {
        Documents.Add(doc);
        doc.Editor.Visibility = Visibility.Collapsed;
        _editors.Children.Add(doc.Editor);
        doc.Editor.Edited += () =>
        {
            doc.Work?.Cancel();
            if (doc == Current) Schedule();
            else ShowTabs();
            BackupLater();
        };
        Select(doc);
        BackupLater();
    }

    public void Select(Document doc)
    {
        if (Current != doc)
        {
            if (Current != null)
            {
                Current.Work?.Cancel();
                Current.Editor.ClosePopups();
            }
            Current = doc;
            _syncing = true;
            _langs.SelectedIndex = (int)doc.Language;
            _syncing = false;
            _editors.UpdateLayout();
            ShowList();
            ShowSqlBar();
            ShowEditors();
            // başqa tabdakı dəyişiklik bu fayla təsir edə bilər
            Schedule();
        }
        if (!doc.Notebook) doc.Editor.Box.Focus();
        ShowTabs();
    }

    void Cycle(int step) => Select(Documents[(Documents.IndexOf(Current) + step + Documents.Count) % Documents.Count]);

    void New() => Insert(new Document());

    public bool CloseTab(Document doc)
    {
        if (!Confirm(doc)) return false;
        doc.Close();
        var index = Documents.IndexOf(doc);
        Documents.RemoveAt(index);
        _editors.Children.Remove(doc.Editor);
        if (doc.NotebookView != null) _editors.Children.Remove(doc.NotebookView);
        if (Documents.Count == 0) Insert(new Document());
        else if (doc == Current) Select(Documents[Math.Min(index, Documents.Count - 1)]);
        else Schedule();
        ShowTabs();
        BackupLater();
        return true;
    }

    bool Confirm(Document doc)
    {
        if (!doc.Dirty) return true;
        Select(doc);
        return Ask($"“{doc.Name}” faylındakı dəyişikliklər saxlanılsın?", MessageBoxButton.YesNoCancel) switch
        {
            MessageBoxResult.Yes => Save(doc),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    bool ConfirmAll() => Documents.ToList().All(Confirm);

    MessageBoxResult Ask(string text, MessageBoxButton buttons, string title = Brand.Product)
    {
        _asking = true;
        try { return MessageBox.Show(this, text, title, buttons); }
        finally { _asking = false; }
    }

    void OpenDialog()
    {
        var dialog = new OpenFileDialog { Filter = Languages.OpenFilter, Multiselect = true };
        if (Current.FilePath != null) dialog.InitialDirectory = Path.GetDirectoryName(Current.FilePath);
        if (dialog.ShowDialog(this) == true) Open(dialog.FileNames);
    }

    public void Open(params string[] paths)
    {
        foreach (var path in paths)
        {
            try
            {
                var full = Path.GetFullPath(path);
                if (Documents.FirstOrDefault(d => string.Equals(d.FilePath, full, StringComparison.OrdinalIgnoreCase)) is { } existing)
                {
                    Select(existing);
                    continue;
                }
                var doc = Document.Open(full);
                var blank = Documents.Count == 1 && Current is { FilePath: null, Text.Length: 0 } ? Current : null;
                Insert(doc);
                if (blank != null) CloseTab(blank);
                Settings.AddRecent(full);
            }
            catch (Exception e) { Ask($"{path}\n\n{e.Message}", MessageBoxButton.OK, "Fayl açılmadı"); }
        }
    }

    bool Save(Document doc, bool choose = false)
    {
        var path = doc.FilePath;
        if (choose || path == null)
        {
            var dialog = new SaveFileDialog
            {
                DefaultExt = doc.Extension, Filter = $"{Languages.Get(doc.Language).Name}|{string.Join(';', Languages.Get(doc.Language).Extensions.Select(e => "*" + e))}",
                FileName = path == null ? "" : doc.Name,
            };
            if (dialog.ShowDialog(this) != true) return false;
            path = Path.GetFullPath(dialog.FileName);
            if (Documents.Any(d => d != doc && string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase)))
            {
                Ask("Bu fayl başqa tabda açıqdır. Əvvəl həmin tabı bağlayın.", MessageBoxButton.OK);
                return false;
            }
        }
        else if (doc.ChangedOnDisk && File.Exists(path)
                 && Ask($"“{doc.Name}” kənarda dəyişib. Üstünə yazılsın?", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return false;
        }

        try
        {
            var moved = path != doc.FilePath;
            try { doc.Save(path); }
            catch (System.Text.EncoderFallbackException)
            {
                if (Ask($"Mətndə {doc.Format.Split(' ')[0]} kodlaşdırmasında olmayan simvol var.\n\nFayl UTF-8 kimi saxlanılsın?",
                        MessageBoxButton.YesNo, "Kodlaşdırma") != MessageBoxResult.Yes) return false;
                doc.UseUtf8();
                doc.Save(path);
            }
            Settings.AddRecent(path);
            if (doc == Current)
            {
                _syncing = true;
                _langs.SelectedIndex = (int)doc.Language;
                _syncing = false;
                if (moved) Schedule();
            }
            ShowTabs();
            return true;
        }
        catch (Exception e)
        {
            Ask(e.Message, MessageBoxButton.OK, "Saxlanmadı");
            return false;
        }
    }

    void SaveAll()
    {
        foreach (var doc in Documents.Where(d => d.Dirty).ToList())
            if (!Save(doc)) return;
        Tell("Bütün tablar saxlanıldı", Theme.Good);
    }

    void Returned()
    {
        if (!IsLoaded || _asking) return;
        var changed = Documents.Where(d => d.ReloadIfClean()).ToList();
        if (Current is { FilePath: not null, Language: Lang.CSharp })
        {
            Workspace.Invalidate();
            Schedule();
        }
        if (changed.Count > 0) Tell("Kənarda dəyişən fayl yeniləndi: " + string.Join(", ", changed.Select(d => d.Name)), Theme.Muted);
        ShowTabs();
    }

    void Schedule()
    {
        Current.Work?.Cancel();
        _timer.Stop();
        _timer.Start();
        _list.Items.Clear();
        Tell("Yoxlanılır…", Theme.Muted);
        ShowTabs();
    }

    async Task Analyze()
    {
        _timer.Stop();
        var doc = Current;
        var work = doc.Work = new CancellationTokenSource();
        try
        {
            var text = doc.Text;
            var (found, project) = await Engine.AnalyzeFile(text, doc.Language, doc.FilePath, work.Token, doc.Sql);
            if (work.IsCancellationRequested || text != doc.Text) return;
            if (project != null && doc.Project?.FilePath != project.FilePath)
            {
                // layihənin tip indeksi əvvəlcədən hazır olsun
                _ = Analysis.Completion.Completer.Complete(text + "\r\nCon", doc.Language, doc.FilePath, text.Length + 5, true, CancellationToken.None)
                    .ContinueWith(t => t.Exception, TaskScheduler.Default);
            }
            doc.Project = project;
            doc.Found = found;
            doc.Editor.SetProblems(found);
            if (doc.Notebook) doc.NotebookView?.SetProblems(found);
            if (doc == Current) ShowList();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (doc == Current) Tell("Analiz xətası: " + e.Message, Theme.Error);
        }
    }

    void ShowList()
    {
        _list.Items.Clear();
        _status.ToolTip = null;
        Results.SetProblemCount(Current.Found?.Count ?? 0);
        if (Current.Found is not { } found) return;

        var doc = Current;
        var text = doc.Text;
        foreach (var p in found.Take(200))
        {
            var row = new DockPanel { Margin = new Thickness(3), Background = Brushes.Transparent };
            if (p.Fixes.FirstOrDefault() is { } fix)
            {
                var button = new Button
                {
                    Content = new TextBlock { Text = fix.Title }, Padding = new Thickness(8, 2, 8, 2),
                    Background = Theme.Button, Foreground = Theme.Text, BorderThickness = new Thickness(0),
                };
                button.Click += (_, _) => { if (doc.Text == text) doc.Editor.Apply(fix.Edits); };
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
            }
            var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(new TextBlock
            {
                Text = $"●  Sətir {Engine.LineAt(text, p.Start)}:  {p.Message}",
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = p.Severity == Severity.Error ? Theme.Error : Theme.Warning,
            });
            if (p.Advice != null && p.Fixes.Count == 0)
                lines.Children.Add(new TextBlock { Text = "     💡 " + p.Advice, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Theme.Muted, FontSize = 12, ToolTip = p.Advice });
            row.Children.Add(lines);
            row.MouseLeftButtonUp += (_, e) =>
            {
                doc.Editor.Box.Focus();
                doc.Editor.Reveal(Math.Min(p.Start, doc.Text.Length), 0);
                Dispatcher.BeginInvoke(doc.Editor.ShowHint, DispatcherPriority.Background);
                e.Handled = true;
            };
            _list.Items.Add(row);
        }

        Results.SetProblemCount(found.Count);
        var errors = found.Count(p => p.Severity == Severity.Error);
        var status = found.Count == 0 ? "✓ Səhv tapılmadı" : $"{errors} xəta, {found.Count - errors} xəbərdarlıq";
        if (doc.Project is { Complete: true } full) status += $"   |   Layihə: {full.Name} ({full.Files} fayl)";
        else if (doc.Project is { } part)
        {
            status += $"   |   {part.Name}: yalnız sintaksis yoxlanılır, səbəb: {part.Missing[0]}";
            _status.ToolTip = string.Join("\n", part.Missing);
        }
        Tell(status, found.Count == 0 ? (doc.Project is { Complete: false } ? Theme.Warning : Theme.Good) : errors > 0 ? Theme.Error : Theme.Warning);
    }

    void Tell(string text, Brush color)
    {
        _status.Text = text;
        _status.Foreground = color;
    }

    void FixAll() => Editor.Apply(TextEdits.SafeEdits(Editor.Problems));

    void Run()
    {
        var doc = Current;
        if (doc.Language == Lang.Sql)
        {
            _ = RunAll(doc);
            return;
        }
        if (doc.FilePath != null && doc.Language == Lang.CSharp && doc.Project == null && doc.Found == null)
        {
            Tell("Layihə hələ oxunur, bir saniyə sonra yenə basın", Theme.Warning);
            return;
        }
        if (doc.Project is { } project && doc.Language == Lang.CSharp)
        {
            var folders = project.Folders;
            var unsaved = Documents.Where(d => d is { Dirty: true, Language: Lang.CSharp, FilePath: not null }
                && folders.Any(f => d.FilePath!.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase))).ToList();
            if (doc.Dirty && !unsaved.Contains(doc)) unsaved.Add(doc);
            if (unsaved.Count > 0)
            {
                Tell($"Layihə diskdən yığılır, əvvəl saxlayın (Ctrl+Alt+S): {string.Join(", ", unsaved.Select(d => d.Name))}", Theme.Warning);
                return;
            }
        }
        try { Tell(Runner.Run(doc.Text, doc.Language, doc.FilePath, doc.Project, !doc.Dirty && !doc.ChangedOnDisk), Theme.Muted); }
        catch (Exception e) { Tell("İşə salınmadı: " + e.Message, Theme.Error); }
    }

    void ShowTabs()
    {
        _tabs.Show(Documents, Current);
        _format.Text = Current.Format;
        Title =$"{(Current.Dirty ? "● " : "")}{Current.Name} - {Brand.Product}";
    }
}

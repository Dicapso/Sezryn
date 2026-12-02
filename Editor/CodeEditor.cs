using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Rendering;
using Sezryn.Analysis;

namespace Sezryn.Editor;

/// <summary>
/// AvalonEdit üzərində kod redaktoru: rəngləmə, səhv xətləri, axtarış nəticələri, mötərizə cütü, qatlama,
/// səhvin altında düzəliş təklifi (Hint) və tamamlama siyahısı.
/// </summary>
public sealed class CodeEditor : Grid
{
    public CodeBox Box { get; } = new()
    {
        ShowLineNumbers = true, Background = Theme.Back, Foreground = Theme.Text, LineNumbersForeground = Theme.Muted,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        BorderThickness = new Thickness(0), Padding = new Thickness(6, 4, 6, 4),
    };
    public List<Problem> Problems { get; private set; } = new();
    public Popup Hint { get; } = new() { Placement = PlacementMode.Relative, StaysOpen = true, AllowsTransparency = true };
    public event Action? Edited;
    public CompletionPopup Completion { get; }
    /// <summary>Ctrl+Alt+klik, Ctrl+Alt+↑/↓, Ctrl+D.</summary>
    public MultiCaret Carets { get; }
    public Minimap Minimap { get; }
    bool _allowMinimap = true;
    /// <summary>Notebook xanalarında minimap olmur.</summary>
    public bool AllowMinimap
    {
        get => _allowMinimap;
        set { _allowMinimap = value; ApplySettings(); }
    }
    public Func<string, int, bool, CancellationToken, Task<Analysis.Completion.CompletionList?>>? Completions { get; set; }
    public bool HasPopup => Hint.IsOpen || Completion.IsOpen;

    IReadOnlyList<Edit> _matches = Array.Empty<Edit>();
    int _match = -1;
    readonly TokenList _tokens = new();
    /// <summary>Son TextChanged-dən bəri sənəddəki dəyişikliklər: tək dəyişiklik hissə-hissə skan olunur.</summary>
    readonly List<(int Offset, int Removed, int Inserted)> _changes = new();
    (int, int)? _brackets;
    Problem? _dismissed;
    Lang _lang;
    readonly FoldingManager _folding;
    readonly FastFoldingGenerator _folds;
    /// <summary>Testlər üçün: qatlama meneceri və onun TextView-ya qoşulub-qoşulmadığı.</summary>
    internal FoldingManager Folding => _folding;
    internal FastFoldingGenerator FoldGenerator => _folds;
    readonly DispatcherTimer _foldLater = new() { Interval = TimeSpan.FromMilliseconds(400) };
    /// <summary>Vəziyyətli dillərdə (XML, HTML, CSS) böyük faylın tam skanı yazmağa fasilə verəndə, fonda.</summary>
    readonly DispatcherTimer _lexLater = new() { Interval = TimeSpan.FromMilliseconds(60) };
    int _lexVersion;
    /// <summary>Son TextChanged-dən bəri əlavə olunan simvollar.</summary>
    int _inserted;
    /// <summary>Bundan böyük vəziyyətli faylda hər hərfdə tam skan edilmir.</summary>
    internal const int BackgroundLexAbove = 100_000;
    /// <summary>Testlər üçün.</summary>
    internal IReadOnlyList<Token> Tokens => _tokens;

    public CodeEditor()
    {
        Background = Theme.Back;
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Children.Add(Box);
        Minimap = new Minimap(Box, _tokens);
        SetColumn(Minimap, 1);
        Children.Add(Minimap);
        Hint.PlacementTarget = Box;
        Children.Add(Hint);
        Completion = new CompletionPopup(this);
        Children.Add(Completion.View);

        var area = Box.TextArea;
        // öz idarəçiləri CodeEditor-unkulardan əvvəl qoşulmalıdır
        Carets = new MultiCaret(Box);
        Carets.Changed += () => { if (Carets.Active) ClosePopups(); };
        area.SelectionBrush = Theme.Selection;
        area.SelectionForeground = null;   // seçimdə də sintaksis rəngləri qalır
        area.SelectionBorder = null;
        area.SelectionCornerRadius = 0;
        area.Caret.CaretBrush = Theme.Accent;
        Box.ContextMenu = Theme.EditMenu(area);
        area.TextView.CurrentLineBackground = Theme.Panel;
        area.TextView.CurrentLineBorder = null;
        area.TextView.LineTransformers.Add(new TokenColorizer(_tokens));
        area.TextView.BackgroundRenderers.Add(new MarkRenderer(() => _matches, () => _match, () => _brackets));
        area.TextView.BackgroundRenderers.Add(new SquiggleRenderer(() => Problems));
        Box.Options.EnableHyperlinks = false;
        Box.Options.EnableEmailHyperlinks = false;
        Box.Options.ConvertTabsToSpaces = true;
        Box.Options.HighlightCurrentLine = true;
        Box.Options.EnableRectangularSelection = true;   // Alt + siçan ilə sütun seçimi

        _folding = FoldingManager.Install(area);
        _folds = FastFoldingGenerator.Replace(area, _folding);
        foreach (var margin in area.LeftMargins.OfType<FoldingMargin>())
        {
            margin.FoldingMarkerBrush = Theme.Muted;
            margin.FoldingMarkerBackgroundBrush = Theme.Back;
            margin.SelectedFoldingMarkerBrush = Theme.Accent;
            margin.SelectedFoldingMarkerBackgroundBrush = Theme.Panel;
        }
        FoldingElementGenerator.TextBrush = Theme.Muted;
        _foldLater.Tick += (_, _) => { _foldLater.Stop(); UpdateFolds(); };
        _lexLater.Tick += (_, _) => { _lexLater.Stop(); LexInBackground(); };

        IsVisibleChanged += (_, _) => { if (!IsVisible) ClosePopups(); };
        Box.PreviewTextInput += (_, e) =>
        {
            // Ctrl+Tab və s. Windows-da "\t" simvolu da yaradır; AltGr (Ctrl+Alt) ilə yazılan @, € qalır
            if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == ModifierKeys.Control) { e.Handled = true; return; }
            if (e.Text.Length != 1 || char.IsControl(e.Text[0])) return;
            var typed = e.Text[0];
            // hərf mətnə düşəndən sonra
            Dispatcher.BeginInvoke(() => Completion.Typed(typed), DispatcherPriority.Normal);
        };
        Box.PreviewMouseDown += (_, _) => Completion.Close();

        Box.Document.Changed += (_, e) =>
        {
            _changes.Add((e.Offset, e.RemovalLength, e.InsertionLength));
            _inserted += e.InsertionLength;
        };
        Box.TextChanged += (_, _) =>
        {
            Rescan();
            // yeni analiz gələnə qədər mövqelər sürüşür, köhnə düzəliş tətbiq edilməməlidir
            Problems = new();
            _matches = Array.Empty<Edit>();
            Hint.IsOpen = false;
            _foldLater.Stop();
            // fayl açılanda və ya böyük mətn yapışdırılanda uzun sətirlər ilk çəkmədən əvvəl gizlənsin
            if (_inserted > TokenColorizer.MaxColumns) UpdateFolds();
            else _foldLater.Start();
            _inserted = 0;
            Edited?.Invoke();
            Dispatcher.BeginInvoke(Completion.Update, DispatcherPriority.Input);
        };
        area.TextView.ScrollOffsetChanged += (_, _) =>
        {
            Hint.IsOpen = false;
            // düzüm sürüşməsi siyahını bağlamasın: yerini yeniləyir, söz görünməyəndə Update özü bağlayır
            if (Completion.IsOpen) Dispatcher.BeginInvoke(Completion.Update, DispatcherPriority.Input);
        };
        Box.SelectionChanged += (_, _) =>
        {
            UpdateBrackets();
            if (Completion.IsOpen) Dispatcher.BeginInvoke(Completion.Update, DispatcherPriority.Input);
            else ShowHint();
        };
        Box.LostKeyboardFocus += (_, _) =>
        {
            if (Box.IsKeyboardFocusWithin) return;
            Completion.Close();
            if (!Hint.IsMouseOver && Hint.Child?.IsMouseOver != true) Hint.IsOpen = false;
        };
        Box.PreviewKeyDown += OnKey;
        Box.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            Box.FontSize = Math.Clamp(Box.FontSize + Math.Sign(e.Delta), 10, 36);
            e.Handled = true;
        };

        ApplySettings();
        // yalnız ağacda olanda abunə: bağlanan tab yaddaşda qalmasın
        Loaded += (_, _) => { Settings.Changed -= ApplySettings; Settings.Changed += ApplySettings; ApplySettings(); };
        Unloaded += (_, _) => Settings.Changed -= ApplySettings;
    }

    void ApplySettings()
    {
        var s = Settings.Current;
        if (Box.FontFamily.Source != s.FontFamily) Box.FontFamily = new FontFamily(s.FontFamily);
        Box.FontSize = s.FontSize;
        Box.Options.IndentationSize = s.TabSize;
        Box.WordWrap = s.WordWrap;
        Box.Options.ShowSpaces = Box.Options.ShowTabs = s.ShowWhitespace;
        Minimap.Visibility = s.ShowMinimap && _allowMinimap ? Visibility.Visible : Visibility.Collapsed;
    }

    public Lang CodeLanguage => _lang;

    public void SetLanguage(Lang lang)
    {
        _lang = lang;
        _changes.Clear();
        _lexVersion++;
        _tokens.Reset(Lexer.Scan(Box.Text, lang));
        Problems = new();
        Hint.IsOpen = false;
        Box.TextArea.TextView.Redraw();
        UpdateFolds();
    }

    void UpdateFolds()
    {
        var text = Box.Text;
        // çox böyük faylda blok qatlaması yazını ləngitməsin; uzun sətirlərin gizlədilməsi isə həmişə lazımdır
        List<NewFolding> folds;
        if (text.Length > 4_000_000) folds = Folds.LongLines(text);
        else
        {
            _tokens.Materialize();
            folds = Folds.For(text, _tokens, _lang);
        }
        // bağlı yaranan blok (uzun sətrin qalanı) menecerin TextView-ya qoşulmasını tələb edir
        var closed = folds.Where(f => f.DefaultClosed).ToHashSet();
        if (closed.Count > 0) _folds.Connect();
        _folding.UpdateFoldings(folds, -1);
        // AvalonEdit DefaultClosed-a yalnız ilk yeniləmədə baxır; Tag yalnız yeni yaranan bloka yazılır,
        // ona görə istifadəçinin açdığı blok yenidən bağlanmır
        if (closed.Count > 0)
            foreach (var fold in _folding.AllFoldings)
                if (fold.Tag is NewFolding source && closed.Contains(source)) fold.IsFolded = true;
        // ayrı menecer TextView-nu özü yeniləmir: sol kənardakı işarələr görünən sətirlər yenidən qurulanda yaranır
        if (!_folds.Connected) Box.TextArea.TextView.Redraw();
    }

    async void LexInBackground()
    {
        var version = _lexVersion;
        var (text, lang) = (Box.Text, _lang);
        List<Token> tokens;
        try { tokens = await Task.Run(() => Lexer.Scan(text, lang)); }
        catch (Exception e) { Log.Error(e, "fonda skan alınmadı"); return; }
        // bu arada yenə yazılıbsa nəticə köhnədir: növbəti fasilə yenisini başladır
        if (version != _lexVersion) return;
        _tokens.Reset(tokens);
        Box.TextArea.TextView.Redraw();
    }

    void Rescan()
    {
        var view = Box.TextArea.TextView;
        if (_changes.Count == 1 && Lexer.Resumable(_lang))
        {
            var (offset, removed, inserted) = _changes[0];
            var (from, to) = _tokens.Update(Box.Document, _lang, offset, removed, inserted);
            // açılan şərh və ya sətir aşağıdakı sətirlərin rəngini də dəyişir
            if (to > from) view.Redraw(from, Math.Min(to, Box.Document.TextLength) - from);
        }
        else if (_changes.Count == 1 && Box.Document.TextLength > BackgroundLexAbove)
        {
            // rənglər yerində sürüşür, dəqiqi fondan gəlir
            var (offset, removed, inserted) = _changes[0];
            _tokens.Shift(offset, removed, inserted);
            _lexVersion++;
            _lexLater.Stop();
            _lexLater.Start();
        }
        else
        {
            _lexVersion++;
            _tokens.Reset(Lexer.Scan(Box.Text, _lang));
            view.Redraw();
        }
        _changes.Clear();
    }

    /// <summary>Kursorun yanındakı mötərizə və onun cütü (sətir və şərhlərdəkilər sayılmır).</summary>
    void UpdateBrackets()
    {
        var old = _brackets;
        _brackets = null;
        var text = Box.Document;
        var at = Box.CaretIndex;
        foreach (var pos in new[] { at - 1, at })
        {
            if (pos < 0 || pos >= text.TextLength || Box.SelectionLength > 0) continue;
            var c = text.GetCharAt(pos);
            var open = "([{".IndexOf(c);
            var close = ")]}".IndexOf(c);
            if (open < 0 && close < 0 || InLiteral(pos)) continue;
            char self = c, other = open >= 0 ? ")]}"[open] : "([{"[close];
            var step = open >= 0 ? 1 : -1;
            var depth = 0;
            for (int i = pos, n = 0; i >= 0 && i < text.TextLength && n < 200_000; i += step, n++)
            {
                var ch = text.GetCharAt(i);
                if (ch != self && ch != other || InLiteral(i)) continue;
                depth += ch == self ? 1 : -1;
                if (depth == 0) { _brackets = (pos, i); break; }
            }
            if (_brackets != null) break;
        }
        if (old != _brackets) Box.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    bool InLiteral(int pos)
    {
        var t = _tokens;
        var i = t.IndexAfter(pos);
        return i < t.Count && t.Start(i) <= pos && t.KindAt(i) is Kind.String or Kind.Comment;
    }

    public void SetProblems(List<Problem> problems)
    {
        Problems = problems;
        _dismissed = null;
        Box.TextArea.TextView.InvalidateLayer(KnownLayer.Caret);
        ShowHint();
    }

    public void ClosePopups()
    {
        Hint.IsOpen = false;
        Completion.Close();
    }

    public void ClearUndo() => Box.ClearUndo();

    public void SetMatches(IReadOnlyList<Edit> matches, int current)
    {
        (_matches, _match) = (matches, current);
        Box.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    /// <summary>Seçir və görünməyirsə ortaya gətirir (qatlanmış blok açılır).</summary>
    public void Reveal(int start, int length)
    {
        start = Math.Clamp(start, 0, Box.Document.TextLength);
        foreach (var fold in _folding.GetFoldingsContaining(start)) fold.IsFolded = false;
        Box.Select(start, length);
        Box.CaretIndex = start + Math.Max(0, Math.Min(length, Box.Document.TextLength - start));
        Box.Select(start, length);
        var location = Box.Document.GetLocation(start);
        Box.ScrollTo(location.Line, location.Column);
    }

    /// <summary>Bir Ctrl+Z hamısını geri alır.</summary>
    public void Apply(IReadOnlyCollection<Edit> edits, bool focus = true)
    {
        if (edits.Count == 0) return;
        double vertical = Box.VerticalOffset, horizontal = Box.HorizontalOffset;
        var caret = Box.CaretIndex;
        var target = caret;
        foreach (var e in edits)
        {
            if (e.Start + e.Length <= caret) target += e.Text.Length - e.Length;
            else if (e.Start < caret) target += e.Start + e.Text.Length - caret;
        }

        var document = Box.Document;
        document.BeginUpdate();
        try
        {
            foreach (var e in edits.OrderByDescending(e => e.Start).ThenByDescending(e => e.Length))
                document.Replace(e.Start, e.Length, e.Text);
        }
        finally { document.EndUpdate(); }
        Box.Select(Math.Clamp(target, 0, document.TextLength), 0);
        Box.CaretIndex = target;
        if (edits.Count > 1)
        {
            Box.ScrollToVerticalOffset(vertical);
            Box.ScrollToHorizontalOffset(horizontal);
        }
        if (focus) Box.Focus();
    }

    Problem? AtCaret()
    {
        int at = Box.CaretIndex, line = Box.GetLineIndexFromCharacterIndex(at);
        return Problems.Where(p => Box.GetLineIndexFromCharacterIndex(p.Start) == line)
            .OrderBy(p => at >= p.Start && at <= p.End ? 0 : 1).ThenBy(p => Math.Abs(p.Start - at)).FirstOrDefault();
    }

    public void ShowHint()
    {
        Hint.IsOpen = false;
        if (!Box.IsKeyboardFocused || Completion.IsOpen || Box.SelectionLength > 0 || AtCaret() is not { } problem || problem == _dismissed) return;
        var rect = Box.GetRectFromCharacterIndex(Math.Min(problem.Start, Box.Document.TextLength));
        if (rect.IsEmpty || rect.Top < 0 || rect.Bottom > Box.ActualHeight) return;

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = problem.Message, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new Thickness(4, 2, 4, 5),
            Foreground = problem.Severity == Severity.Error ? Theme.Error : Theme.Warning,
        });
        if (problem.Advice != null)
            stack.Children.Add(new TextBlock
            {
                Text = "💡 " + problem.Advice, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new Thickness(4, 0, 4, 6),
                Foreground = Theme.Muted, FontSize = 12.5,
            });
        for (var i = 0; i < problem.Fixes.Count; i++)
        {
            var fix = problem.Fixes[i];
            var button = new Button
            {
                Content = new TextBlock { Text = fix.Title + (i == 0 ? "     Alt+Enter" : "") },
                HorizontalContentAlignment = HorizontalAlignment.Left, Focusable = false,
                Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(2),
                Background = Theme.Button, Foreground = Theme.Text, BorderThickness = new Thickness(0),
            };
            button.Click += (_, _) => Apply(fix.Edits);
            stack.Children.Add(button);
        }
        Hint.Child = new Border
        {
            Child = stack, Background = Theme.Panel, BorderBrush = Theme.Border,
            BorderThickness = new Thickness(1), Padding = new Thickness(4),
        };
        Hint.HorizontalOffset = Math.Max(0, rect.X);
        Hint.VerticalOffset = rect.Bottom + 5;
        Hint.IsOpen = true;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (Completion.Key(key, mods))
        {
            e.Handled = true;
            return;
        }
        if (key == Key.Space && mods == ModifierKeys.Control) Completion.Invoke();
        else if (key == Key.Enter && mods == ModifierKeys.Alt)
        {
            if (AtCaret()?.Fixes.FirstOrDefault() is { } fix) Apply(fix.Edits);
        }
        else if (key == Key.Escape)
        {
            // açıq təklif yoxdursa Esc axtarışı bağlayır
            if (!Hint.IsOpen) return;
            _dismissed = AtCaret();
            Hint.IsOpen = false;
        }
        // seçim varsa Tab/Shift+Tab sətirləri içəri/çölə çəkir (AvalonEdit özü)
        else if (key == Key.Tab && mods == ModifierKeys.None && Box.SelectionLength == 0) Box.Type(new string(' ', Box.Options.IndentationSize));
        else if (key == Key.Enter && mods == ModifierKeys.None)
        {
            var at = Box.SelectionStart;
            var line = Box.Document.GetLineByOffset(at);
            var head = Box.Document.GetText(line.Offset, at - line.Offset);
            var indent = head[..(head.Length - head.TrimStart(' ', '\t').Length)];
            var tail = head.TrimEnd();
            if (tail.EndsWith('{') || tail.EndsWith('[') || tail.EndsWith('(') && _lang is Lang.Sql or Lang.PowerShell
                || (_lang == Lang.Python && tail.EndsWith(':'))
                || (_lang == Lang.Sql && tail.EndsWith("BEGIN", StringComparison.OrdinalIgnoreCase))
                || (Languages.IsMarkup(_lang) && OpensTag(tail))) indent += new string(' ', Box.Options.IndentationSize);
            Box.Type("\r\n" + indent);
        }
        else return;
        e.Handled = true;
    }

    /// <summary>Sətir bağlanmamış açan teqlə bitirsə: &lt;div&gt;, amma &lt;br/&gt; və &lt;/div&gt; yox.</summary>
    static bool OpensTag(string line)
    {
        if (!line.EndsWith('>') || line.EndsWith("/>") || line.EndsWith("-->")) return false;
        var open = line.LastIndexOf('<');
        if (open < 0 || open + 1 >= line.Length || line[open + 1] is '/' or '!' or '?') return false;
        var name = new string(line[(open + 1)..].TakeWhile(ch => char.IsLetterOrDigit(ch) || ch is '-' or ':' or '.').ToArray());
        var voids = new[] { "br", "hr", "img", "input", "meta", "link", "area", "base", "col", "embed", "source", "track", "wbr" };
        return name.Length > 0 && !voids.Contains(name.ToLowerInvariant()) && !line[open..].Contains("</" + name, StringComparison.OrdinalIgnoreCase);
    }
}

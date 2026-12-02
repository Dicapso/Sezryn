using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Sezryn.Analysis;

namespace Sezryn.Editor;

public sealed class SearchBar : Border
{
    public TextBox Query { get; } = Field();
    public TextBox With { get; } = Field();
    public TextBlock Count { get; } = new() { Foreground = Theme.Muted, MinWidth = 120, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
    public ToggleButton CaseButton { get; } = Toggle("Aa", "Böyük/kiçik hərf fərqli");
    public ToggleButton WordButton { get; } = Toggle("söz", "Yalnız tam söz");
    public ToggleButton RegexButton { get; } = Toggle(".*", "Regex; əvəzdə $1, \\n, \\t");

    readonly StackPanel _replaceRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 0) };
    readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(200) };
    CodeEditor? _editor;
    Search.Result _result = new();
    int _current = -1, _anchor;

    public bool IsOpen => Visibility == Visibility.Visible;

    public SearchBar()
    {
        Visibility = Visibility.Collapsed;
        Background = Theme.Panel;
        BorderBrush = Theme.Button;
        BorderThickness = new Thickness(0, 1, 0, 1);
        Padding = new Thickness(8, 5, 8, 5);

        var find = new StackPanel { Orientation = Orientation.Horizontal };
        find.Children.Add(Label("Axtar"));
        find.Children.Add(Query);
        find.Children.Add(CaseButton);
        find.Children.Add(WordButton);
        find.Children.Add(RegexButton);
        find.Children.Add(Count);
        find.Children.Add(Button("↑", "Əvvəlki (Shift+F3)", () => Next(-1)));
        find.Children.Add(Button("↓", "Növbəti (F3)", () => Next(1)));
        find.Children.Add(Button("×", "Bağla (Esc)", Close));

        _replaceRow.Children.Add(Label("Əvəz et"));
        _replaceRow.Children.Add(With);
        _replaceRow.Children.Add(Button("Əvəz et", "Enter", ReplaceOne));
        _replaceRow.Children.Add(Button("Hamısını əvəz et", "Ctrl+Alt+Enter; bir Ctrl+Z geri alır", ReplaceAll));

        var rows = new StackPanel();
        rows.Children.Add(find);
        rows.Children.Add(_replaceRow);
        Child = rows;

        Query.ContextMenu = Theme.EditMenu(Query);
        With.ContextMenu = Theme.EditMenu(With);
        Query.TextChanged += (_, _) => Update(true);
        foreach (var toggle in new[] { CaseButton, WordButton, RegexButton }) toggle.Click += (_, _) => Update(true);
        _later.Tick += (_, _) => { _later.Stop(); Update(false); };

        PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) Close();
            else if (key == Key.Enter && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt) && With.IsVisible) ReplaceAll();
            else if (key == Key.Enter && With.IsKeyboardFocused) ReplaceOne();
            else if (key == Key.Enter && Query.IsKeyboardFocused) Next(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1);
            else return;
            e.Handled = true;
        };
    }

    public void Attach(CodeEditor? editor)
    {
        if (_editor != null)
        {
            _editor.Edited -= TextEdited;
            _editor.SetMatches(Array.Empty<Edit>(), -1);
        }
        _editor = editor;
        if (editor == null) return;
        editor.Edited += TextEdited;
        _anchor = editor.Box.SelectionStart;
        if (IsOpen) Update(false);
    }

    void TextEdited()
    {
        if (!IsOpen) return;
        // köhnə mövqelərlə əvəzləmə olmasın
        _result = new Search.Result();
        _current = -1;
        _later.Stop();
        _later.Start();
    }

    public void Open(bool replace)
    {
        if (_editor == null) return;
        _editor.ClosePopups();
        Visibility = Visibility.Visible;
        _replaceRow.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
        _anchor = _editor.Box.SelectionStart;
        var selected = _editor.Box.SelectedText;
        if (selected.Length is > 0 and < 200 && !selected.Contains('\n') && RegexButton.IsChecked != true) Query.Text = selected;
        Update(true);
        UpdateLayout();
        Query.Focus();
        Query.SelectAll();
    }

    public void Close()
    {
        _later.Stop();
        Visibility = Visibility.Collapsed;
        _editor?.SetMatches(Array.Empty<Edit>(), -1);
        _editor?.Box.Focus();
    }

    void Update(bool jump)
    {
        if (_editor == null || !IsOpen) return;
        var options = new SearchOptions(CaseButton.IsChecked == true, WordButton.IsChecked == true, RegexButton.IsChecked == true);
        _result = Search.Find(_editor.Box.Text, Query.Text, options);
        var from = jump ? _anchor : _editor.Box.SelectionStart;
        _current = _result.Matches.FindIndex(m => m.Start >= from);
        if (_current < 0 && _result.Matches.Count > 0) _current = 0;
        Show(jump);
    }

    void Show(bool reveal)
    {
        var matches = _result.Matches;
        Count.Text = _result.Error ?? (matches.Count > 0 ? $"{_current + 1} / {matches.Count}" : Query.Text.Length > 0 ? "Tapılmadı" : "");
        Count.Foreground = _result.Error != null || (matches.Count == 0 && Query.Text.Length > 0) ? Theme.Error : Theme.Muted;
        _editor!.SetMatches(matches, _current);
        if (reveal && _current >= 0) _editor.Reveal(matches[_current].Start, matches[_current].Length);
    }

    public void Next(int step)
    {
        if (_editor == null) return;
        if (!IsOpen) { Open(false); return; }
        if (_later.IsEnabled) { _later.Stop(); Update(false); }
        var matches = _result.Matches;
        if (matches.Count == 0) return;

        // kursor əl ilə köçürülübsə oradan davam edir
        int start = _editor.Box.SelectionStart, length = _editor.Box.SelectionLength;
        var here = _current >= 0 && matches[_current].Start == start && matches[_current].Length == length;
        var next = here ? _current + step : step > 0 ? matches.FindIndex(m => m.Start >= start) : matches.FindLastIndex(m => m.Start < start);
        if (!here && next < 0) next = step > 0 ? 0 : matches.Count - 1;
        _current = (next + matches.Count) % matches.Count;
        Show(true);
        _anchor = matches[_current].Start;
    }

    void ReplaceOne()
    {
        if (_editor == null) return;
        if (_later.IsEnabled) { _later.Stop(); Update(false); }
        if (_current < 0 || _current >= _result.Matches.Count) return;

        var edit = Search.Replacement(_result, _current, With.Text);
        _editor.Apply(new[] { edit }, focus: false);
        _later.Stop();
        // əvəz olunan mətn təkrar tapılmasın
        _anchor = edit.Start + edit.Text.Length + (edit.Length == 0 ? 1 : 0);
        Update(true);
    }

    void ReplaceAll()
    {
        if (_editor == null) return;
        if (_later.IsEnabled) { _later.Stop(); Update(false); }
        var edits = Enumerable.Range(0, _result.Matches.Count).Select(i => Search.Replacement(_result, i, With.Text)).ToList();
        if (edits.Count == 0) return;
        _editor.Apply(edits, focus: false);
        _later.Stop();
        Update(false);
        Count.Text = $"{edits.Count} əvəz olundu";
        Count.Foreground = Theme.Good;
    }

    static TextBox Field() => new()
    {
        Width = 280, Padding = new Thickness(4, 3, 4, 3), FontFamily = new System.Windows.Media.FontFamily("Consolas"),
        Background = Theme.Back, Foreground = Theme.Text, CaretBrush = Theme.Accent, BorderBrush = Theme.Line, SelectionBrush = Theme.Selection,
    };

    static TextBlock Label(string text) => new() { Text = text, Width = 58, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center };

    static ToggleButton Toggle(string text, string tip) => new()
    {
        Content = text, ToolTip = tip, Focusable = false, Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(4, 0, 0, 0),
    };

    static Button Button(string text, string tip, Action action)
    {
        var button = new Button
        {
            Content = text, ToolTip = tip, Focusable = false, Padding = new Thickness(9, 2, 9, 2), Margin = new Thickness(4, 0, 0, 0),
            Background = Theme.Button, Foreground = Theme.Text, BorderThickness = new Thickness(0),
        };
        button.Click += (_, _) => action();
        return button;
    }
}

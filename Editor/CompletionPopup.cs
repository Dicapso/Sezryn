using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Sezryn.Analysis;
using Sezryn.Analysis.Completion;

namespace Sezryn.Editor;

public sealed class CompletionPopup
{
    public Popup View { get; } = new() { Placement = PlacementMode.Bottom, StaysOpen = true, AllowsTransparency = true };
    public ListBox List { get; } = new()
    {
        MaxHeight = 230, Width = 470, Focusable = false, Background = Theme.Panel, Foreground = Theme.Text, BorderThickness = new Thickness(0),
        FontFamily = new FontFamily("Consolas"), FontSize = 14,
    };
    public bool IsOpen => View.IsOpen;
    /// <summary>Tamamlamada udulan son xəta: diaqnostika üçün.</summary>
    internal Exception? LastError { get; private set; }

    readonly CodeEditor _editor;
    readonly TextBlock _detail = new() { Foreground = Theme.Muted, Width = 458, TextWrapping = TextWrapping.Wrap, MaxHeight = 56, Margin = new Thickness(6, 4, 6, 4) };
    CancellationTokenSource? _work;
    CompletionList? _items;
    int _start = -1;
    bool _explicit, _moved;

    public CompletionPopup(CodeEditor editor)
    {
        _editor = editor;
        View.PlacementTarget = editor.Box;

        var style = new Style(typeof(ListBoxItem), (Style)Theme.LoadStyles()[typeof(ListBoxItem)]);
        style.Setters.Add(new Setter(UIElement.FocusableProperty, false));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(4, 1, 4, 1)));
        List.ItemContainerStyle = style;

        var panel = new StackPanel();
        panel.Children.Add(List);
        panel.Children.Add(_detail);
        View.Child = new Border { Child = panel, Background = Theme.Panel, BorderBrush = Theme.Border, BorderThickness = new Thickness(1) };

        List.SelectionChanged += (_, _) => ShowDetail();
        List.PreviewMouseLeftButtonDown += (_, e) =>
        {
            var source = e.OriginalSource as DependencyObject;
            while (source is not null and not ListBoxItem) source = source is Visual ? VisualTreeHelper.GetParent(source) : null;
            if (source is not ListBoxItem row) return;   // sürüşdürmə zolağı
            List.SelectedItem = row;
            Commit();
            e.Handled = true;
        };
    }

    public void Close()
    {
        _work?.Cancel();
        _work = null;
        _items = null;
        _start = -1;
        View.IsOpen = false;
    }

    /// <summary>Hərf yazılanda çağırılır.</summary>
    public void Typed(char c)
    {
        // bütün mətni yox, yalnız sətrin kursora qədərki hissəsini oxuyur: böyük faylda hər hərfdə sətir yaratmasın
        var document = _editor.Box.Document;
        var caret = _editor.Box.CaretIndex;
        if (caret == 0 || caret > document.TextLength) return;
        var line = document.GetLineByOffset(caret);
        var head = document.GetText(line.Offset, caret - line.Offset);

        var lang = _editor.CodeLanguage;
        // HTML/XML-də "<" və "</" teq siyahısını açır
        if (c == '.' || (c is '<' or '/' && Languages.IsMarkup(lang) && head.EndsWith('<') | head.EndsWith("</")))
        {
            _ = Request(caret, false);
            return;
        }
        if (!Completer.IsWord(c, lang)) { Close(); return; }

        var start = line.Offset + Completer.WordStart(head, head.Length, lang);
        if (start == _start) return;   // eyni söz: Update süzür
        if (start >= caret || char.IsDigit(document.GetCharAt(start))) { Close(); return; }
        _ = Request(start, false);
    }

    public void Invoke() => _ = Request(Completer.WordStart(_editor.Box.Text, _editor.Box.CaretIndex, _editor.CodeLanguage), true);

    void Show(CompletionList? list, CancellationTokenSource work)
    {
        if (work.IsCancellationRequested || work != _work) return;
        if (list == null || list.Items.Count == 0) { View.IsOpen = false; return; }
        _items = list;
        _start = list.Start;
        try { Update(); }
        catch (Exception e)
        {
            LastError = e;
            Close();
        }
    }

    async Task Request(int start, bool explicitly)
    {
        Close();
        if (_editor.Completions is not { } source) return;
        var work = _work = new CancellationTokenSource();
        (_start, _explicit, _moved) = (start, explicitly, false);
        try
        {
            var list = await source(_editor.Box.Text, _editor.Box.CaretIndex, explicitly, work.Token);
            // çağıran SynchronizationContext-siz ola bilər: nəticə həmişə UI axınında tətbiq olunur
            if (_editor.Dispatcher.CheckAccess()) Show(list, work);
            else await _editor.Dispatcher.InvokeAsync(() => Show(list, work));
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            // tamamlama yazmağa heç vaxt mane olmamalıdır
            System.Diagnostics.Debug.WriteLine(e);
            LastError = e;
            if (work == _work) Close();
        }
    }

    /// <summary>Mətn və ya kursor dəyişəndə siyahını yazılan hissəyə görə süzür.</summary>
    public void Update()
    {
        if (_start < 0) return;
        var box = _editor.Box;
        var document = box.Document;
        var caret = box.CaretIndex;
        if (caret < _start || caret > document.TextLength || box.SelectionLength > 0 || !box.IsKeyboardFocused) { Close(); return; }
        var typed = document.GetText(_start, caret - _start);
        if (!typed.All(c => Completer.IsWord(c, _editor.CodeLanguage))) { Close(); return; }
        // nöqtədən və ya "<"-dən sonra söz boşdursa da açıq qalır
        if (typed.Length == 0 && !_explicit && !(_start > 0 && document.GetCharAt(_start - 1) is '.' or '<' or '/')) { Close(); return; }
        if (_items == null) return;

        var best = Completer.Filter(_items.Items, typed);
        // söz tam yazılıbsa Enter-ə mane olmasın
        if (best.Count == 0 || (!_explicit && best.Count == 1 && best[0].Label == typed))
        {
            View.IsOpen = false;
            return;
        }

        List.Items.Clear();
        foreach (var item in best)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = Short(item.Kind), Width = 48, Foreground = Theme.Accent });
            row.Children.Add(new TextBlock { Text = item.Label, Foreground = Theme.Text });
            if (item.Note != null) row.Children.Add(new TextBlock { Text = "  " + item.Note, Foreground = Theme.Muted });
            List.Items.Add(new ListBoxItem { Content = row, Tag = item });
        }
        List.SelectedIndex = 0;
        List.ScrollIntoView(List.Items[0]);
        _moved = false;

        var rect = box.GetRectFromCharacterIndex(_start);
        if (rect.IsEmpty || rect.Bottom < 0 || rect.Top > box.ViewportHeight || rect.X < 0 || rect.X > box.ViewportWidth) { Close(); return; }
        View.PlacementRectangle = new Rect(rect.X, rect.Y, 1, rect.Height + 4);
        _editor.Hint.IsOpen = false;
        View.IsOpen = true;
        ShowDetail();
    }

    void ShowDetail() => _detail.Text = (List.SelectedItem as ListBoxItem)?.Tag is CompletionItem item ? item.Detail() : "";

    /// <returns>true: düymə siyahıya aid idi.</returns>
    public bool Key(Key key, ModifierKeys mods)
    {
        if (!IsOpen || mods != ModifierKeys.None) return false;
        var count = List.Items.Count;
        switch (key)
        {
            case System.Windows.Input.Key.Down: Move((List.SelectedIndex + 1) % count); return true;
            case System.Windows.Input.Key.Up: Move((List.SelectedIndex - 1 + count) % count); return true;
            case System.Windows.Input.Key.PageDown: Move(Math.Min(count - 1, List.SelectedIndex + 10)); return true;
            case System.Windows.Input.Key.PageUp: Move(Math.Max(0, List.SelectedIndex - 10)); return true;
            case System.Windows.Input.Key.Escape: Close(); return true;
            case System.Windows.Input.Key.Tab: Commit(); return true;
            case System.Windows.Input.Key.Enter:
                var typed = _editor.Box.Document.GetText(_start, _editor.Box.CaretIndex - _start);
                // heç nə yazılmayıbsa və ya söz tamdırsa Enter yeni sətirdir
                if (!_moved && (typed.Length == 0 || ((ListBoxItem)List.SelectedItem).Tag is CompletionItem item && item.Label == typed))
                {
                    Close();
                    return false;
                }
                Commit();
                return true;
        }
        return false;
    }

    void Move(int index)
    {
        List.SelectedIndex = index;
        List.ScrollIntoView(List.Items[index]);
        _moved = true;
    }

    void Commit()
    {
        if (_items == null || (List.SelectedItem as ListBoxItem)?.Tag is not CompletionItem item) return;
        var edits = new List<Edit> { new(_start, _editor.Box.CaretIndex - _start, item.Label) };
        if (item.Namespace != null) edits.Add(new Edit(_items.UsingAt, 0, $"using {item.Namespace};\r\n"));
        Close();
        _editor.Apply(edits);
        Close();
    }

    static string Short(ItemKind kind) => kind switch
    {
        ItemKind.Keyword => "açar", ItemKind.Method => "metod", ItemKind.Property => "xüs", ItemKind.Field => "sahə",
        ItemKind.Event => "hadis", ItemKind.Type => "tip", ItemKind.Namespace => "ad.f", ItemKind.Variable => "dəy", _ => "söz",
    };
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Sezryn.Editor;

public sealed class TabStrip : ScrollViewer
{
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    string _shown = "";
    Document? _current;

    public event Action<Document>? Selected;
    public event Action<Document>? CloseRequested;

    public TabStrip()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        Background = Theme.Panel;
        Content = _row;
        PreviewMouseWheel += (_, e) =>
        {
            ScrollToHorizontalOffset(HorizontalOffset - e.Delta);
            e.Handled = true;
        };
    }

    public void Show(IReadOnlyList<Document> docs, Document? current)
    {
        // eyni adlı fayllarda qovluq da yazılır
        var labels = docs.Select(d =>
            (d.Dirty ? "● " : "") + (d.FilePath != null && docs.Count(x => x.Name == d.Name) > 1
                ? $"{Path.GetFileName(Path.GetDirectoryName(d.FilePath))}\\{d.Name}" : d.Name)).ToList();

        // hər hərfdə çağırılır, dəyişiklik yoxdursa yenidən qurmuruq
        var state = string.Join('|', docs.Select((d, i) => $"{d.GetHashCode()}:{labels[i]}:{d.FilePath}:{d == current}"));
        if (state == _shown) return;
        _shown = state;

        var switched = current != _current;
        _current = current;
        _row.Children.Clear();

        for (var i = 0; i < docs.Count; i++)
        {
            var doc = docs[i];
            var active = doc == current;
            var close = new Button
            {
                Content = "×", Focusable = false, ToolTip = "Bağla (Ctrl+W)",
                Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(5, 0, 5, 1), BorderThickness = new Thickness(0),
                Background = active ? Theme.Back : Theme.Panel, Foreground = Theme.Muted,
            };
            close.Click += (_, e) => { CloseRequested?.Invoke(doc); e.Handled = true; };

            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = labels[i], Foreground = active ? Theme.Text : Theme.Muted, VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(close);

            var tab = new Border
            {
                Child = content, ToolTip = doc.FilePath ?? doc.Name, Padding = new Thickness(12, 6, 6, 6),
                Background = active ? Theme.Back : Theme.Panel,
                BorderBrush = active ? Theme.Border : Theme.Panel, BorderThickness = new Thickness(0, 2, 0, 0),
            };
            tab.MouseDown += (_, e) =>
            {
                if (e.ChangedButton == MouseButton.Middle) CloseRequested?.Invoke(doc);
                else if (e.ChangedButton == MouseButton.Left) Selected?.Invoke(doc);
                e.Handled = true;
            };
            _row.Children.Add(tab);
            if (active && switched) Dispatcher.BeginInvoke(new Action(tab.BringIntoView), System.Windows.Threading.DispatcherPriority.Background);
        }
    }
}

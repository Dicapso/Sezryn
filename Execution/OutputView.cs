using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Sezryn.Editor;

namespace Sezryn.Execution;

public enum OutputKind { Out, Err, Value, Error, Info }

/// <summary>Kernel-in yazdığı yer. Hər axından çağırmaq olar.</summary>
public interface IOutput
{
    void Write(OutputKind kind, string text);
    void Table(DataTable table, bool truncated);
    /// <summary>Python input(): istifadəçi cavab yazır; null = ləğv.</summary>
    Task<string?> Ask(string prompt);
}

/// <summary>Jupyter çıxışı kimi: mətn, xəta, dəyər və cədvəllər ardıcıl.</summary>
public sealed class OutputView : StackPanel, IOutput
{
    const int MaxText = 200_000;
    static readonly FontFamily Mono = new("Consolas");

    TextBox? _last;
    OutputKind _lastKind;
    public List<DataGrid> Grids { get; } = new();
    public string PlainText => string.Join("\n", Children.OfType<TextBox>().Select(t => t.Text));

    public OutputView()
    {
        Margin = new Thickness(0, 2, 0, 2);
    }

    public void Clear() => Run(() =>
    {
        Children.Clear();
        Grids.Clear();
        _last = null;
    });

    public void Header(string text) => Run(() =>
    {
        _last = null;
        Children.Add(new TextBlock { Text = text, Foreground = Theme.Accent, FontFamily = Mono, FontSize = 12, Margin = new Thickness(4, 6, 0, 2) });
    });

    public void Write(OutputKind kind, string text) => Run(() =>
    {
        if (text.Length == 0) return;
        if (_last == null || _lastKind != kind || kind is OutputKind.Value or OutputKind.Error)
        {
            _last = new TextBox
            {
                IsReadOnly = true, BorderThickness = new Thickness(0), Background = kind == OutputKind.Error ? Error : Brushes.Transparent,
                FontFamily = Mono, FontSize = 13, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(4, 1, 4, 1),
                Foreground = kind switch
                {
                    OutputKind.Err => Theme.Warning, OutputKind.Error => Theme.Error, OutputKind.Value => Theme.Accent, OutputKind.Info => Theme.Muted, _ => Theme.Text,
                },
            };
            _last.ContextMenu = Theme.EditMenu(_last);
            _lastKind = kind;
            Children.Add(_last);
        }
        // sətir sonu növbəti yazıda əlavə olunur: qutunun sonunda boş sətir qalmasın
        var add = (kind == OutputKind.Value ? "Out: " : "") + text;
        var pending = _last.Tag is true ? "\n" : "";
        _last.Tag = add.EndsWith('\n');
        _last.AppendText(pending + add.TrimEnd('\n') + (add.EndsWith("\n\n") ? "\n" : ""));
        // sonsuz dövrə proqramı yaddaşı doldurmasın
        if (_last.Text.Length > MaxText) _last.Text = "…\n" + _last.Text[^MaxText..];
    });

    public void Table(DataTable table, bool truncated) => Run(() =>
    {
        _last = null;
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, MaxHeight = 320, Margin = new Thickness(4, 2, 4, 2),
            ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader, SelectionUnit = DataGridSelectionUnit.CellOrRowHeader,
            FontFamily = Mono, HorizontalAlignment = HorizontalAlignment.Left,
        };
        for (var i = 0; i < table.Columns.Count; i++)
        {
            // indekslə bağlanır: sütun adında nöqtə və mötərizə ola bilər
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = table.Columns[i].ColumnName.Replace("_", "__"),
                Binding = new Binding($"[{i}]") { Converter = Cells.Instance, Mode = BindingMode.OneWay },
                MaxWidth = 420,
            });
        }
        grid.ItemsSource = table.DefaultView;
        // cədvəl üzərində təkər səhifəni də sürüşdürsün
        grid.PreviewMouseWheel += (_, e) =>
        {
            if (FindScroll(grid) is { } inner && (e.Delta > 0 ? inner.VerticalOffset > 0 : inner.VerticalOffset < inner.ScrollableHeight)) return;
            e.Handled = true;
            RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
        };
        Grids.Add(grid);
        Children.Add(grid);
        Children.Add(new TextBlock
        {
            Text = $"{table.Rows.Count} sətir" + (truncated ? $" (yalnız ilk {table.Rows.Count} göstərilir)" : ""),
            Foreground = Theme.Muted, FontSize = 11.5, Margin = new Thickness(6, 0, 0, 4),
        });
    });

    public Task<string?> Ask(string prompt)
    {
        var answer = new TaskCompletionSource<string?>();
        Run(() =>
        {
            _last = null;
            var row = new DockPanel { Margin = new Thickness(4, 2, 4, 2) };
            var send = new Button { Content = "Göndər", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
            var box = new TextBox { MinWidth = 260, FontFamily = Mono, Background = Theme.Back, Foreground = Theme.Text, CaretBrush = Theme.Accent, BorderBrush = Theme.Accent };
            DockPanel.SetDock(send, Dock.Right);
            row.Children.Add(new TextBlock { Text = prompt.Length > 0 ? prompt : "giriş:", Foreground = Theme.Accent, FontFamily = Mono, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            DockPanel.SetDock(row.Children[0], Dock.Left);
            row.Children.Add(send);
            row.Children.Add(box);
            void Done(string? value)
            {
                Children.Remove(row);
                answer.TrySetResult(value);
            }
            send.Click += (_, _) => Done(box.Text);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { Done(box.Text); e.Handled = true; }
                else if (e.Key == Key.Escape) { Done(null); e.Handled = true; }
            };
            Children.Add(row);
            box.Focus();
        });
        return answer.Task;
    }

    void Run(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.InvokeAsync(action);
    }

    static readonly Brush Error = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0x66, 0x7A));

    static ScrollViewer? FindScroll(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer found) return found;
            if (FindScroll(child) is { } nested) return nested;
        }
        return null;
    }

    sealed class Cells : IValueConverter
    {
        public static readonly Cells Instance = new();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
        {
            null or DBNull => "NULL",
            byte[] bytes => "0x" + System.Convert.ToHexString(bytes.Length > 64 ? bytes[..64] : bytes) + (bytes.Length > 64 ? "…" : ""),
            DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd") : d.ToString("yyyy-MM-dd HH:mm:ss.fff"),
            string s when s.Length > 500 => s[..500] + "…",
            _ => System.Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
        };

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }
}

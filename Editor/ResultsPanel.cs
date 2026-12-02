using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Sezryn.Execution;

namespace Sezryn.Editor;

/// <summary>Aşağı panel: problemlər və proqramın çıxışı (hər sənədin öz çıxışı).</summary>
public sealed class ResultsPanel : DockPanel
{
    public enum Page { Problems, Output }

    readonly ToggleButton _problems = Tab("Problemlər"), _output = Tab("Çıxış");
    readonly TextBlock _hint = new() { Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), FontSize = 12 };
    readonly ScrollViewer _outputHost = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(4, 0, 4, 8) };
    readonly UIElement _list;

    public OutputView? Output { get; private set; }

    public ResultsPanel(UIElement problemsList)
    {
        _list = problemsList;
        Background = Theme.Panel;
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 4, 6, 4) };
        header.Children.Add(_problems);
        header.Children.Add(_output);
        header.Children.Add(_hint);
        SetDock(header, Dock.Top);
        Children.Add(header);
        var body = new Grid();
        body.Children.Add(problemsList);
        body.Children.Add(_outputHost);
        Children.Add(body);

        _hint.Text = "F5: bütün fayl   Ctrl+Enter: seçilmiş hissə / xana   Ctrl+F5: xarici konsol";
        _problems.Click += (_, _) => Show(Page.Problems);
        _output.Click += (_, _) => Show(Page.Output);
        Show(Page.Problems);
    }

    public void SetProblemCount(int count) => _problems.Content = count == 0 ? "Problemlər" : $"Problemlər ({count})";

    public void SetOutput(OutputView view)
    {
        if (Output == view) return;
        if (Output != null) Output.LayoutUpdated -= Follow;
        Output = view;
        _outputHost.Content = view;
        view.LayoutUpdated += Follow;
    }

    // yeni çıxış gələndə sona sürüşür (istifadəçi yuxarı qalxmayıbsa)
    double _height;
    void Follow(object? sender, EventArgs e)
    {
        if (Output == null || Math.Abs(Output.ActualHeight - _height) < 1) return;
        var atBottom = _outputHost.VerticalOffset >= _outputHost.ScrollableHeight - Math.Max(40, Output.ActualHeight - _height + 4);
        _height = Output.ActualHeight;
        if (atBottom) _outputHost.ScrollToEnd();
    }

    public void Show(Page page)
    {
        _problems.IsChecked = page == Page.Problems;
        _output.IsChecked = page == Page.Output;
        _list.Visibility = page == Page.Problems ? Visibility.Visible : Visibility.Collapsed;
        _outputHost.Visibility = page == Page.Output ? Visibility.Visible : Visibility.Collapsed;
    }

    public bool ShowingOutput => _output.IsChecked == true;

    static ToggleButton Tab(string text) => new() { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 4, 0), Focusable = false };
}

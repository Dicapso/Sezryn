using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Sezryn.Editor;

/// <summary>Şrift, ölçü, tab ölçüsü, sətir bükmə, boşluqların görünməsi, sessiyanın bərpası və son fayllar siyahısı.</summary>
public sealed class SettingsDialog : Window
{
    readonly ComboBox _font = new() { Height = 28 };
    readonly ComboBox _size = new() { Height = 28, IsEditable = true };
    readonly CheckBox _restore = new()
    {
        Content = "Açılışda əvvəlki tabları qaytar (çöküşdən sonra saxlanmamış mətn də bərpa olunur)",
        Foreground = Theme.Text, Margin = new Thickness(0, 4, 0, 4),
    };
    readonly ComboBox _tab = new() { Height = 28, Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
    readonly CheckBox _wrap = new() { Content = "Uzun sətirləri bük", Foreground = Theme.Text, Margin = new Thickness(0, 4, 0, 4) };
    readonly CheckBox _minimap = new() { Content = "Sağda minimap", Foreground = Theme.Text, Margin = new Thickness(0, 4, 0, 4) };
    readonly CheckBox _spaces = new() { Content = "Boşluq və tab simvollarını göstər", Foreground = Theme.Text, Margin = new Thickness(0, 4, 0, 4) };
    readonly TextBlock _sample = new() { Text = "Console.WriteLine(\"Salam, dünya\"); // ə ş ğ ı ö ü ç 0O 1lI", Foreground = Theme.Text, Margin = new Thickness(0, 10, 0, 0) };
    readonly Settings _edit = Settings.Current.Copy();

    public SettingsDialog()
    {
        Title = "Parametrlər";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Theme.Panel;
        Resources.MergedDictionaries.Add(Theme.LoadStyles());
        SourceInitialized += (_, _) => Theme.DarkTitleBar(this);

        var installed = Fonts.SystemFontFamilies.Select(f => f.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Settings.MonoFonts.Where(installed.Contains)) _font.Items.Add(f);
        if (!_font.Items.Contains(_edit.FontFamily)) _font.Items.Insert(0, _edit.FontFamily);
        _font.SelectedItem = _edit.FontFamily;
        foreach (var s in new[] { 12, 13, 14, 15, 16, 18, 20, 22, 24, 28 }) _size.Items.Add(s.ToString());
        _size.Text = _edit.FontSize.ToString("0.#");
        _restore.IsChecked = _edit.RestoreSession;
        foreach (var t in new[] { 2, 4, 8 }) _tab.Items.Add(t);
        _tab.SelectedItem = _edit.TabSize;
        _wrap.IsChecked = _edit.WordWrap;
        _spaces.IsChecked = _edit.ShowWhitespace;
        _minimap.IsChecked = _edit.ShowMinimap;

        var grid = new Grid { Margin = new Thickness(18) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var row = 0;
        void Line(string label, FrameworkElement field)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var text = new TextBlock { Text = label, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
            Grid.SetRow(text, row);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            if (field.Margin == default) field.Margin = new Thickness(0, 4, 0, 4);
            grid.Children.Add(text);
            grid.Children.Add(field);
            row++;
        }
        Line("Şrift", _font);
        Line("Ölçü", _size);
        Line("", _sample);
        Line("Tab ölçüsü", _tab);
        Line("Sətirlər", _wrap);
        Line("Boşluqlar", _spaces);
        Line("Minimap", _minimap);
        Line("Sessiya", _restore);

        var clear = new Button
        {
            Content = $"Son faylları təmizlə ({_edit.Recent.Count})", HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 4, 10, 4), Background = Theme.Button, Foreground = Theme.Text, IsEnabled = _edit.Recent.Count > 0,
        };
        clear.Click += (_, _) =>
        {
            _edit.Recent.Clear();
            clear.Content = "Son faylları təmizlə (0)";
            clear.IsEnabled = false;
        };
        Line("Son fayllar", clear);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        Button Make(string text, bool primary)
        {
            var b = new Button
            {
                Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(6, 0, 0, 0),
                Background = primary ? Theme.Primary : Theme.Button, Foreground = primary ? Theme.OnPrimary : Theme.Text,
            };
            buttons.Children.Add(b);
            return b;
        }
        var ok = Make("Yadda saxla", true);
        ok.IsDefault = true;
        Make("Ləğv et", false).IsCancel = true;
        ok.Click += (_, _) =>
        {
            _edit.FontFamily = _font.SelectedItem as string ?? _edit.FontFamily;
            if (double.TryParse(_size.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var size))
                _edit.FontSize = size;
            _edit.RestoreSession = _restore.IsChecked == true;
            _edit.TabSize = _tab.SelectedItem as int? ?? _edit.TabSize;
            _edit.WordWrap = _wrap.IsChecked == true;
            _edit.ShowWhitespace = _spaces.IsChecked == true;
            _edit.ShowMinimap = _minimap.IsChecked == true;
            Settings.Apply(_edit);
            DialogResult = true;
        };

        _font.SelectionChanged += (_, _) => Preview();
        _size.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Preview()));
        _size.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(Preview);
        Preview();

        var stack = new StackPanel();
        stack.Children.Add(grid);
        buttons.Margin = new Thickness(18, 0, 18, 18);
        stack.Children.Add(buttons);
        Content = stack;
    }

    void Preview()
    {
        if (_font.SelectedItem is string f) _sample.FontFamily = new FontFamily(f);
        if (double.TryParse(_size.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s))
            _sample.FontSize = Math.Clamp(s, 10, 36);
    }
}

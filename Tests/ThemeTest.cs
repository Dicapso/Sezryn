using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sezryn;
using Sezryn.Editor;

/// <summary>Kontrast (WCAG) və bütün interfeys vəziyyətlərinin görüntüsü.</summary>
static class ThemeTest
{
    static int _failed;

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "OK   " : "FAIL ") + name);
        if (!ok) _failed++;
    }

    static IEnumerable<Color> Colors(Brush brush) =>
        brush is LinearGradientBrush gradient ? gradient.GradientStops.Select(s => s.Color) : new[] { ((SolidColorBrush)brush).Color };

    static double Luminance(Color c)
    {
        double F(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B);
    }

    static double Ratio(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    static Color Over(Color top, Color under, double alpha) => Color.FromRgb(
        (byte)(top.R * alpha + under.R * (1 - alpha)), (byte)(top.G * alpha + under.G * (1 - alpha)), (byte)(top.B * alpha + under.B * (1 - alpha)));

    static void Contrast()
    {
        var back = Colors(Theme.Back).First();
        var code = new[] { ("mətn", Theme.Text), ("açar söz", Theme.Key), ("sətir", Theme.Str), ("rəqəm", Theme.Num), ("şərh", Theme.Com), ("simvol", Theme.Sym) };
        var worst = double.MaxValue;
        void Pair(string name, Brush text, IEnumerable<Color> backs, double needed)
        {
            var ratio = backs.Min(b => Ratio(Colors(text).First(), b));
            worst = Math.Min(worst, ratio);
            Check(ratio >= needed, $"{name}: {ratio:0.00} (lazım {needed})");
        }

        foreach (var (name, brush) in code) Pair(name + " / redaktor", brush, new[] { back }, 4.5);
        // seçim 40%, axtarış nəticəsi öz alfası ilə üstə düşür
        var selected = Over(Colors(Theme.Selection).First(), back, 0.4);
        var match = Colors(Theme.MatchCurrent).First();
        var found = Over(match, back, match.A / 255.0);
        foreach (var (name, brush) in code) Pair(name + " / seçim və axtarış", brush, new[] { selected, found }, 3.0);

        var surfaces = new[] { Theme.Back, Theme.Panel, Theme.Button, Theme.Hover }.SelectMany(Colors).ToArray();
        Pair("mətn / bütün səthlər", Theme.Text, surfaces, 4.5);
        Pair("solğun mətn / fon, panel", Theme.Muted, new[] { Theme.Back, Theme.Panel }.SelectMany(Colors), 4.5);
        Pair("vurğu / panel, seçilmiş sətir", Theme.Accent, new[] { Theme.Panel, Theme.Hover }.SelectMany(Colors), 4.5);
        foreach (var (name, brush) in new[] { ("xəta", Theme.Error), ("xəbərdarlıq", Theme.Warning), ("uğur", Theme.Good) })
            Pair(name + " / panel", brush, new[] { Theme.Back, Theme.Panel }.SelectMany(Colors), 4.5);
        Pair("əsas düymə", Theme.OnPrimary, Colors(Theme.Primary), 4.5);
        Pair("basılı seçim düyməsi", Theme.OnPrimary, Colors(Theme.Violet), 4.5);
    }

    static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    public static int Run(string folder)
    {
        var thread = new Thread(() =>
        {
            try { Contrast(); States(folder); }
            catch (Exception e) { Check(false, e.ToString()); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return _failed;
    }

    static void States(string folder)
    {
        var w = new MainWindow { Height = 800 };
        w.Show();
        w.Activate();
        Wait(1500);
        var box = w.Editor.Box;
        var code = "using System;\r\n// Salam proqramı\r\nvar ad = \"Elvin\";\r\nvar say = 42;\r\nConsol.WriteLine(ad + say);\r\n"
                   + string.Concat(Enumerable.Range(0, 40).Select(i => $"Console.WriteLine({i}); // sətir {new string('.', i == 1 ? 160 : 2)}\r\n"));
        box.Text = code;
        box.Focus();
        box.CaretIndex = code.IndexOf("Consol.", StringComparison.Ordinal) + 3;
        Wait(3000);
        w.Editor.ShowHint();
        Wait(300);

        var parts = new List<(string Name, FrameworkElement Element)>();
        Save(w, (FrameworkElement)w.Content, Path.Combine(folder, "theme-window.png"),
            w.Editor.Hint.IsOpen ? (w.Editor.Hint.Child, box.TranslatePoint(new Point(w.Editor.Hint.HorizontalOffset, w.Editor.Hint.VerticalOffset), (UIElement)w.Content)) : null);

        w.Finder.CaseButton.IsChecked = true;
        w.Finder.Open(true);
        w.Finder.Query.Text = "Console";
        Wait(500);
        Save(w, (FrameworkElement)w.Content, Path.Combine(folder, "theme-search.png"), null);
        w.Finder.Close();

        box.Text = "Conso";
        box.Focus();
        box.CaretIndex = 5;
        w.Editor.Completion.Invoke();
        for (var i = 0; i < 80 && !w.Editor.Completion.IsOpen; i++) Wait(100);
        var pop = w.Editor.Completion;
        object? F(string n) => typeof(CompletionPopup).GetField(n, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(pop);
        var direct = Sezryn.Analysis.Completion.Completer.Complete("Conso", Sezryn.Analysis.Lang.CSharp, null, 5, true, default).Result;
        Check(pop.IsOpen, $"tamamlama açıldı (aktiv={w.IsActive}, fokus={box.IsKeyboardFocused}, start={F("_start")}, items={(F("_items") as Sezryn.Analysis.Completion.CompletionList)?.Items.Count}, rows={pop.List.Items.Count}, lang={w.Current.Language}, text='{box.Text}', caret={box.CaretIndex}, direct={direct?.Items.Count}, error={pop.LastError})");
        if (w.Editor.Completion.IsOpen) Save(w, (FrameworkElement)w.Editor.Completion.View.Child, Path.Combine(folder, "theme-completion.png"), null);
        w.Editor.ClosePopups();

        var combo = Find<ComboBox>((DependencyObject)w.Content)!;
        combo.IsDropDownOpen = true;
        Wait(400);
        var popup = (Popup)combo.Template.FindName("PART_Popup", combo);
        Check(popup.IsOpen, "dil siyahısı açıldı");
        Save(w, (FrameworkElement)popup.Child, Path.Combine(folder, "theme-combo.png"), null);
        combo.SelectedIndex = 1;
        Check(w.Current.Language == Sezryn.Analysis.Lang.Python, "dil siyahıdan dəyişir");
        combo.IsDropDownOpen = false;

        var menu = box.ContextMenu!;
        menu.PlacementTarget = box;
        menu.IsOpen = true;
        Wait(400);
        Save(w, menu, Path.Combine(folder, "theme-menu.png"), null);
        box.SelectAll();
        Check(((MenuItem)menu.Items[5]).Header.Equals("Hamısını seç"), "menyu Azərbaycan dilindədir");
        menu.IsOpen = false;

        box.Text = code;
        Wait(300);
        var bars = All<ScrollBar>(box).Where(b => b.IsVisible).ToList();
        Check(bars.Count == 2 && bars.All(b => b.Track != null), "iki sürüşdürmə zolağı işləyir");
        ScrollBar.PageDownCommand.Execute(null, bars.First(b => b.Orientation == Orientation.Vertical));
        Wait(300);
        Check(box.VerticalOffset > 0, "zolaq mətni sürüşdürür");

        box.Text = "";
        w.Close();
    }

    static T? Find<T>(DependencyObject root) where T : DependencyObject => All<T>(root).FirstOrDefault();

    static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in All<T>(child)) yield return nested;
        }
    }

    static void Save(Window w, FrameworkElement element, string path, (UIElement Child, Point At)? popup)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, new Rect(element.RenderSize));
            var own = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            own.Render(element);
            dc.DrawImage(own, new Rect(element.RenderSize));
            if (popup is { } p)
            {
                var top = new RenderTargetBitmap((int)p.Child.RenderSize.Width, (int)p.Child.RenderSize.Height, 96, 96, PixelFormats.Pbgra32);
                top.Render(p.Child);
                dc.DrawImage(top, new Rect(p.At, p.Child.RenderSize));
            }
        }
        var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        png.Save(stream);
    }
}

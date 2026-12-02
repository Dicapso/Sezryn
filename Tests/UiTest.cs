using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sezryn;
using Microsoft.CodeAnalysis;
using Sezryn.Analysis;

/// <summary>Əsl pəncərəni açıb yazı, təklif, düzəliş, undo, fayl və işəsalma axınını yoxlayır.</summary>
static class UiTest
{
    static int _failed;

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "OK   " : "FAIL ") + name);
        if (!ok) _failed++;
    }

    static void MarkClean(MainWindow w)
    {
        foreach (var doc in w.Documents)
        {
            typeof(Sezryn.Editor.Document).GetProperty("Saved")!.SetValue(doc, doc.Text);
            typeof(Sezryn.Editor.Document).GetProperty("Dirty")!.SetValue(doc, false);
        }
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
            try { Scenario(folder); }
            catch (Exception e) { Check(false, e.ToString()); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return _failed;
    }

    /// <summary>Real layihə faylını açır, yalnız yaddaşda pozur, saxlamadan bağlayır.</summary>
    public static int RunProject(string folder, string file)
    {
        var thread = new Thread(() =>
        {
            try { ProjectScenario(folder, file); }
            catch (Exception e) { Check(false, e.ToString()); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return _failed;
    }

    static void ProjectScenario(string folder, string file)
    {
        var w = new MainWindow(file);
        w.Show();
        w.Activate();
        var clock = Stopwatch.StartNew();
        string Status() => ((TextBlock)typeof(MainWindow).GetField("_status", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!).Text;
        while (!Status().Contains("Layihə") && clock.ElapsedMilliseconds < 15000) Wait(50);
        Console.WriteLine($"layihə ilk dəfə hazır: {clock.ElapsedMilliseconds} ms :: {Status()}");
        Check(w.Editor.Problems.All(p => p.Severity != Severity.Error), "real faylda yalançı xəta yoxdur");

        var box = w.Editor.Box;
        var original = box.Text;
        var at = original.IndexOf("InitializeComponent", StringComparison.Ordinal);
        Check(at >= 0, "InitializeComponent tapıldı");
        box.Focus();
        box.Select(at, "InitializeComponent".Length);
        box.SelectedText = "InitializeComponet";
        box.Select(at + 4, 0);
        box.ScrollToLine(Math.Max(0, box.GetLineIndexFromCharacterIndex(at) - 4));

        clock.Restart();
        while (w.Editor.Problems.Count == 0 && clock.ElapsedMilliseconds < 10000) Wait(25);
        Console.WriteLine($"yazıdan təklifə qədər: {clock.ElapsedMilliseconds} ms");
        Wait(500);
        w.Editor.ShowHint();
        Wait(300);
        Shot(w, Path.Combine(folder, "editor-project.png"));

        w.Editor.Apply(TextEdits.SafeEdits(w.Editor.Problems));
        Check(box.Text == original, "F8 məntiqi orijinalı bərpa etdi");
        MarkClean(w);
        w.Close();
    }

    static object? Call(MainWindow w, string method, params object[] args) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, args);

    static void Scenario(string folder)
    {
        var w = new MainWindow();
        w.Show();
        w.Activate();
        Wait(2500);
        var box = w.Editor.Box;
        box.Focus();

        const string code = "var siyahı = new List<string>();\r\nsiyahı.Ad(\"Elvin\");\r\n\r\nforeahc (var ad in siyahı)\r\n{\r\n    Consol.WriteLine(“Salam, ” + ad);\r\n}\r\n\r\nint say = siyahı.Count\r\nConsole.WritLine(say);";
        foreach (var ch in code.Replace("\r\n", "\n"))
        {
            var at = box.SelectionStart;
            box.SelectedText = ch == '\n' ? "\r\n" : ch.ToString();
            box.Select(at + (ch == '\n' ? 2 : 1), 0);
        }
        var watch = Stopwatch.StartNew();
        while (w.Editor.Problems.Count == 0 && watch.ElapsedMilliseconds < 6000) Wait(25);
        Console.WriteLine($"yazı bitəndən təklifə qədər: {watch.ElapsedMilliseconds} ms");
        Check(w.Editor.Problems.Count >= 5, $"səhvlər tapıldı ({w.Editor.Problems.Count})");

        box.Select(code.IndexOf("Consol.", StringComparison.Ordinal) + 3, 0);
        Wait(400);
        w.Editor.ShowHint();
        Wait(300);
        Check(w.Editor.Hint.IsOpen, $"təklif pəncərəsi açıldı (fokus={box.IsKeyboardFocused}, aktiv={w.IsActive}, seçim={box.SelectionLength}, problem={w.Editor.Problems.Count})");
        Shot(w, Path.Combine(folder, "editor-errors.png"));

        if (w.Editor.Hint.IsOpen)
        {
            var button = ((StackPanel)((Border)w.Editor.Hint.Child).Child).Children.OfType<Button>().First();
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(box.Text.Contains("Console.WriteLine(“"), "təklif düyməsi düzəltdi");
            box.Undo();
            Check(box.Text == code, "undo təklifi geri aldı");
        }

        Wait(1800);
        var f8 = w.InputBindings.OfType<KeyBinding>().First(b => b.Key == Key.F8);
        ((RoutedCommand)f8.Command).Execute(null, w);
        var fixedCode = box.Text;
        Wait(2200);
        Check(w.Editor.Problems.Count == 0, "F8-dən sonra səhv yoxdur: " + string.Join("; ", w.Editor.Problems.Select(p => p.Message)));
        Shot(w, Path.Combine(folder, "editor-fixed.png"));
        box.Undo();
        Check(box.Text == code, "bir undo F8-in hamısını geri aldı");
        box.Redo();

        var dll = Path.Combine(folder, "run test", "program.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        Check(CSharpAnalyzer.Compile(fixedCode, true).Emit(dll).Success, "C# kompilyasiya olundu");
        File.WriteAllText(Path.ChangeExtension(dll, ".runtimeconfig.json"),
            "{\"runtimeOptions\":{\"tfm\":\"net8.0\",\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"8.0.0\"}}}");
        using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Runner.CommandLine(ScriptAnalyzer.Find("dotnet.exe")!, dll, "")) { RedirectStandardOutput = true, UseShellExecute = false })!)
        {
            var output = p.StandardOutput.ReadToEnd();
            Check(output.Contains("Salam, Elvin") && output.Contains("1"), "proqram işlədi: " + output.Trim());
        }

        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        box.Text = "class A {";
        box.Select(box.Text.Length, 0);
        box.RaiseEvent(key);
        Check(box.Text == "class A {\r\n    ", "Enter avtomatik içəri çəkdi");

        var file = Path.Combine(folder, "roundtrip.py");
        var original = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("ad = 'Bakı'\nprint(ad)\n")).ToArray();
        File.WriteAllBytes(file, original);
        w.Open(file);
        Call(w, "Save", w.Current, false);
        box = w.Editor.Box;
        Check(File.ReadAllBytes(file).SequenceEqual(original), "saxlama BOM və LF-i qorudu");

        var big = string.Concat(Enumerable.Range(0, 3000).Select(i => $"x{i} = {i}\r\n"));
        watch.Restart();
        box.Text = big;
        box.ScrollToLine(1500);
        Wait(50);
        Console.WriteLine($"3000 sətir açılıb çəkildi: {watch.ElapsedMilliseconds} ms");

        MarkClean(w);
        w.Close();
    }

    static void Shot(MainWindow w, string path)
    {
        var root = (FrameworkElement)w.Content;
        var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, area);
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None }, null, area);
            // Popup ayrıca HWND-dir
            if (w.Editor.Hint is { IsOpen: true, Child: FrameworkElement child })
            {
                var at = w.Editor.Box.TranslatePoint(new Point(w.Editor.Hint.HorizontalOffset, w.Editor.Hint.VerticalOffset), root);
                dc.DrawRectangle(new VisualBrush(child), null, new Rect(at, child.RenderSize));
            }
        }
        var bitmap = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        png.Save(stream);
    }
}

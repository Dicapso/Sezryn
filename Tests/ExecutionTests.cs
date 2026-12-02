using System.Data;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sezryn;
using Sezryn.Analysis;
using Sezryn.Editor;
using Sezryn.Execution;

/// <summary>Proqramdaxili icra, notebook və dırnaq düzəlişləri.</summary>
static class ExecutionTests
{
    static int _failed, _passed;

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "OK   " : "FAIL ") + name.Replace("\r", "").Replace("\n", "⏎"));
        if (ok) _passed++; else _failed++;
    }

    /// <summary>Test çıxışı: input() suallarına avtomatik cavab verir.</summary>
    sealed class Capture : IOutput
    {
        public readonly List<(OutputKind Kind, string Text)> Items = new();
        public readonly List<DataTable> Tables = new();
        public string? Answer = "Elvin";
        public string All => string.Concat(Items.Select(i => i.Text));
        public string Of(OutputKind kind) => string.Concat(Items.Where(i => i.Kind == kind).Select(i => i.Text));
        public void Write(OutputKind kind, string text) { lock (Items) Items.Add((kind, text)); }
        public void Table(DataTable table, bool truncated) => Tables.Add(table);
        public Task<string?> Ask(string prompt) => Task.FromResult(Answer);
    }

    static async Task<Capture> Run(IKernel kernel, string code, int cell = 1, int timeout = 20000)
    {
        var output = new Capture();
        using var cancel = new CancellationTokenSource(timeout);
        try { await kernel.Run(new[] { new CellRun(code, cell, output) }, cancel.Token); }
        catch (OperationCanceledException) { output.Write(OutputKind.Error, "TIMEOUT"); }
        return output;
    }

    public static async Task<int> Run(string folder)
    {
        await Quotes();
        await Python(folder);
        await JavaScript(folder);
        await PowerShell(folder);
        await CSharp(folder);
        var ui = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try { Ui(folder); }
            catch (Exception e) { Check(false, e.ToString()); }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        Console.WriteLine($"İCRA KEÇDİ {_passed} / {_passed + _failed}");
        return _failed;
    }

    static async Task Quotes()
    {
        foreach (var (lang, broken, expected) in new[]
        {
            (Lang.CSharp, "Console.WriteLine(\"Salam);", "Console.WriteLine(\"Salam\");"),
            (Lang.Python, "print(\"salam)", "print(\"salam\")"),
            (Lang.Python, "ad = 'Elvin\nprint(ad)", "ad = 'Elvin'\nprint(ad)"),
            (Lang.JavaScript, "console.log('x);", "console.log('x');"),
            (Lang.Json, "{\"a\": \"b}", "{\"a\": \"b\"}"),
            (Lang.PowerShell, "Write-Host \"salam", "Write-Host \"salam\""),
            (Lang.Sql, "SELECT * FROM Users WHERE Ad = 'Elvin", "SELECT * FROM Users WHERE Ad = 'Elvin'"),
        })
        {
            var found = await Engine.Analyze(broken, lang);
            var quote = found.FirstOrDefault(p => p.Message.StartsWith("Dırnaq"));
            var fixedText = quote?.Fixes.FirstOrDefault() is { } fix ? TextEdits.Apply(broken, fix.Edits) : broken;
            Check(quote != null && fixedText == expected && quote.Advice != null,
                $"[{lang}] dırnaq: {broken} -> {fixedText} :: {string.Join(" | ", found.Select(p => p.Message + " => " + string.Join("/", p.Fixes.Select(f => f.Title))))}");
            // təkrarlanan yalançı xətalar olmasın
            Check(found.Count(p => p.Severity == Severity.Error) <= 2, $"[{lang}] dırnaqdan sonra xəta selləri yoxdur: {found.Count}");
        }
        var advice = await Engine.Analyze("def f(:\n    pass", Lang.Python);
        Check(advice.All(p => p.Fixes.Count > 0 || p.Advice != null), "düzəlişi olmayan xətanın izahı var: " + string.Join(" | ", advice.Select(p => p.Message + " 💡" + p.Advice)));
    }

    static async Task Python(string folder)
    {
        using var kernel = Kernels.For(Lang.Python, Path.Combine(folder, "x.py"), () => null)!;
        var a = await Run(kernel, "ad = 'Elvin'\nsay = 3\nprint('Salam,', ad)");
        Check(a.Of(OutputKind.Out).Contains("Salam, Elvin"), "Python print: " + a.All);
        var b = await Run(kernel, "say * 2", 2);
        Check(b.Of(OutputKind.Value).Contains("6"), "Python: dəyişən xanalar arasında qalır, son ifadə göstərilir: " + b.All);
        var c = await Run(kernel, "x = 1\ny = x +\n", 3);
        Check(c.Of(OutputKind.Error).Contains("SyntaxError"), "Python sintaksis xətası: " + c.All);
        var d = await Run(kernel, "def f():\n    return 1 / 0\nf()", 4);
        Check(d.Of(OutputKind.Error).Contains("ZeroDivisionError") && d.Of(OutputKind.Error).Contains("<xana 4>") && !d.All.Contains("kernel.py"), "Python traceback yalnız istifadəçi kodu: " + d.All);
        var e = await Run(kernel, "cavab = input('Adınız: ')\nprint('Salam', cavab)", 5);
        Check(e.Of(OutputKind.Out).Contains("Salam Elvin"), "Python input() proqramın içində işləyir: " + e.All);
        var f = await Run(kernel, "import sys; print('xəta axını', file=sys.stderr); print('Ə ə Ş ş 😀')", 6);
        Check(f.Of(OutputKind.Err).Contains("xəta axını") && f.Of(OutputKind.Out).Contains("Ə ə Ş ş 😀"), "Python stderr və Unicode: " + f.All);

        var clock = Stopwatch.StartNew();
        using var stop = new CancellationTokenSource(1500);
        var loop = new Capture();
        try { await kernel.Run(new[] { new CellRun("while True:\n    pass", 7, loop) }, stop.Token); } catch (OperationCanceledException) { }
        Check(clock.ElapsedMilliseconds < 5000 && loop.All.Contains("Dayandırıldı"), $"sonsuz dövrə dayandırıldı ({clock.ElapsedMilliseconds} ms)");
        var g = await Run(kernel, "print('yenidən')", 8);
        Check(g.Of(OutputKind.Out).Contains("yenidən"), "dayandırmadan sonra kernel yenidən başladı");
        var h = await Run(kernel, "print(ad)", 9);
        Check(h.Of(OutputKind.Error).Contains("NameError"), "yeni kernel-də köhnə dəyişən yoxdur (gözlənilən)");
    }

    static async Task JavaScript(string folder)
    {
        using var kernel = Kernels.For(Lang.JavaScript, Path.Combine(folder, "x.js"), () => null)!;
        var a = await Run(kernel, "let say = 21;\nconst ad = 'Elvin';\nconsole.log('Salam', ad);");
        Check(a.Of(OutputKind.Out).Contains("Salam Elvin"), "JS console.log: " + a.All);
        var b = await Run(kernel, "say * 2", 2);
        Check(b.Of(OutputKind.Value).Contains("42"), "JS: let xanalar arasında qalır: " + b.All);
        var c = await Run(kernel, "const fs = require('fs'); fs.existsSync('.')", 3);
        Check(c.Of(OutputKind.Value).Contains("true"), "JS require: " + c.All);
        var d = await Run(kernel, "await new Promise(r => setTimeout(r, 50)); console.log('gözlədi')", 4);
        Check(d.Of(OutputKind.Out).Contains("gözlədi"), "JS üst səviyyədə await: " + d.All);
        var e = await Run(kernel, "yoxFunksiya()", 5);
        Check(e.Of(OutputKind.Error).Contains("ReferenceError"), "JS xəta: " + e.All);
    }

    static async Task PowerShell(string folder)
    {
        using var kernel = Kernels.For(Lang.PowerShell, Path.Combine(folder, "x.ps1"), () => null)!;
        var a = await Run(kernel, "$ad = 'Elvin'\nWrite-Host \"Salam, $ad\"\nWrite-Output 5");
        Check(a.Of(OutputKind.Out).Contains("Salam, Elvin") && a.Of(OutputKind.Out).Contains("5"), "PowerShell Write-Host və çıxış: " + a.All);
        Check(!a.All.Contains("CLIXML"), "PowerShell-in texniki XML sətri görünmür");
        var b = await Run(kernel, "$ad.Length", 2);
        Check(b.Of(OutputKind.Out).Contains("5"), "PowerShell: dəyişən xanalar arasında qalır: " + b.All);
        var c = await Run(kernel, "Get-Item C:\\YoxYol_Sezryn", 3);
        Check(c.Of(OutputKind.Err).Length > 0, "PowerShell xəta: " + c.All);
        var d = await Run(kernel, "Get-Process -Id $PID | Select-Object Id, ProcessName", 4);
        Check(d.Of(OutputKind.Out).Contains("ProcessName"), "PowerShell cədvəl formatı: " + d.All);
    }

    static async Task CSharp(string folder)
    {
        using var kernel = Kernels.For(Lang.CSharp, Path.Combine(folder, "x.cs"), () => null)!;
        Capture one = new(), two = new();
        await kernel.Run(new[] { new CellRun("var ad = \"Elvin\";\nConsole.WriteLine(\"Birinci \" + ad);", 1, one), new CellRun("Console.WriteLine(\"İkinci \" + ad.Length);", 2, two) }, default);
        Check(one.All.Contains("Birinci Elvin") && !one.All.Contains("İkinci") && two.All.Contains("İkinci 5"), $"C# xanaları: çıxış öz xanasına düşür ({one.All.Trim()} | {two.All.Trim()})");
        var bad = await Run(kernel, "Console.WriteLine(yox);");
        Check(bad.Of(OutputKind.Error).Contains("yox"), "C# kompilyasiya xətası çıxışda: " + bad.All);
        var thrown = await Run(kernel, "throw new InvalidOperationException(\"sınaq\");");
        Check(thrown.All.Contains("sınaq"), "C# istisna çıxışda: " + thrown.All);
    }

    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);

    static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static bool Until(Func<bool> done, int ms = 15000)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.ElapsedMilliseconds < ms) Wait(50);
        return done();
    }

    static void Press(IntPtr window, Key key, ModifierKeys mods)
    {
        var state = new byte[256];
        if (mods.HasFlag(ModifierKeys.Control)) state[0x11] = state[0xA2] = 0x80;
        if (mods.HasFlag(ModifierKeys.Shift)) state[0x10] = state[0xA0] = 0x80;
        SetKeyboardState(state);
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        long info = 1 | (long)MapVirtualKey(vk, 0) << 16;
        PostMessage(window, 0x100, (IntPtr)vk, (IntPtr)info);
        Wait(60);
        PostMessage(window, 0x101, (IntPtr)vk, (IntPtr)(info | 1L << 30 | 1L << 31));
        Wait(60);
        SetKeyboardState(new byte[256]);
        Wait(80);
    }

    static void Ui(string folder)
    {
        var file = Path.Combine(folder, "defter.py");
        var source = "# %% Hazırlıq\r\nad = 'Elvin Həsənov'\r\nsay = 3\r\n\r\n# %% Hesab\r\nprint(ad.upper())\r\nsay * 10\r\n";
        File.WriteAllText(file, source);
        var cmdBefore = Process.GetProcessesByName("cmd").Length;
        var w = new MainWindow(file) { Height = 860 };
        w.Show();
        w.Activate();
        var handle = new WindowInteropHelper(w).Handle;
        Wait(2500);
        var doc = w.Current;

        // adi rejimdə F5: çıxış proqramın içində
        var f5 = w.InputBindings.OfType<KeyBinding>().First(b => b.Key == Key.F5 && b.Modifiers == ModifierKeys.None);
        ((RoutedCommand)f5.Command).Execute(null, w);
        Check(Until(() => doc.Output.PlainText.Contains("ELVIN HƏSƏNOV") && doc.Output.PlainText.Contains("30")), "F5: çıxış proqramın Çıxış panelindədir: " + doc.Output.PlainText.Replace("\n", " "));
        Check(w.Results.ShowingOutput, "Çıxış paneli özü açıldı");
        Check(Process.GetProcessesByName("cmd").Length <= cmdBefore, "cmd pəncərəsi açılmadı");

        // notebook
        var toggle = (System.Windows.Controls.Primitives.ToggleButton)typeof(MainWindow).GetField("_notebook", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Wait(800);
        var view = doc.NotebookView!;
        Check(view.Cells.Count == 2 && view.Cells[0].Title == "Hazırlıq" && view.Cells[1].Editor.Box.Text.StartsWith("print"), $"notebook: {view.Cells.Count} xana, başlıqlar oxundu");
        Check(!doc.Dirty && doc.Text == source.Replace("\r\n", "\r\n"), "notebook-a keçmək faylı dəyişmir");

        view.Cells[0].Editor.Box.Focus();
        Wait(200);
        Press(handle, Key.Enter, ModifierKeys.Shift);
        Check(Until(() => view.Cells[0].Counter.Text != "[*]" && view.Cells[0].Counter.Text != "[ ]"), "Shift+Enter birinci xananı işlətdi: " + view.Cells[0].Counter.Text);
        Check(view.Cells[1].Editor.Box.IsKeyboardFocused, "Shift+Enter növbəti xanaya keçdi");
        Press(handle, Key.Enter, ModifierKeys.Control);
        Check(Until(() => view.Cells[1].Output.PlainText.Contains("Out: 30")), "Ctrl+Enter ikinci xananı işlətdi, çıxış xananın altında: " + view.Cells[1].Output.PlainText.Replace("\n", " "));
        Press(handle, Key.Enter, ModifierKeys.Shift);
        Wait(500);
        Check(view.Cells.Count == 3 && view.Cells[2].Editor.Box.IsKeyboardFocused, "sonuncu xanada Shift+Enter yeni xana yaratdı");

        foreach (var ch in "cavab = input('Ad: ')\rprint('Salam', cavab)") { if (ch == '\r') Press(handle, Key.Enter, ModifierKeys.None); else { PostMessage(handle, 0x102, (IntPtr)ch, (IntPtr)1); Wait(10); } }
        Wait(300);
        Press(handle, Key.Enter, ModifierKeys.Control);
        Check(Until(() => view.Cells[2].Output.Children.OfType<DockPanel>().Any()), "input() üçün xananın altında giriş sahəsi çıxdı");
        var input = view.Cells[2].Output.Children.OfType<DockPanel>().FirstOrDefault()?.Children.OfType<TextBox>().FirstOrDefault();
        if (input != null)
        {
            input.Text = "Rauf";
            input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(input)!, 0, Key.Enter) { RoutedEvent = UIElement.KeyDownEvent });
        }
        Check(Until(() => view.Cells[2].Output.PlainText.Contains("Salam Rauf")), "input cavabı proqrama getdi: " + view.Cells[2].Output.PlainText.Replace("\n", " "));
        Check(doc.Text.Contains("# %%\r\ncavab = input") && doc.Dirty, "yeni xana fayla # %% ilə yazıldı");

        view.Cells[0].Editor.Box.Text = "ad = 'Elvin'\r\nprint(ad";
        Check(Until(() => view.Cells[0].Editor.Problems.Count > 0, 6000), "xanadakı xəta xananın öz redaktorunda göstərilir: " + string.Join(" | ", view.Cells[0].Editor.Problems.Select(p => p.Message)));
        Save(w, Path.Combine(folder, "notebook.png"));

        foreach (var d in w.Documents)
        {
            typeof(Document).GetProperty("Saved")!.SetValue(d, d.Text);
            typeof(Document).GetProperty("Dirty")!.SetValue(d, false);
        }
        w.Close();
    }

    static void Save(Window w, string path)
    {
        var root = (FrameworkElement)w.Content;
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, new Rect(root.RenderSize));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(root.RenderSize));
        }
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        png.Save(stream);
    }
}

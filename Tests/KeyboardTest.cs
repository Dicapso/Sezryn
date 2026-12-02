using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sezryn;

/// <summary>
/// Düymələr Windows mesajı kimi yalnız test pəncərəsinə göndərilir.
/// SendInput işlədilmir: istifadəçinin açıq proqramına düymə getməsin.
/// </summary>
static class KeyboardTest
{
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] static extern bool EndDialog(IntPtr window, IntPtr result);

    static int _failed, _skipped;
    static MainWindow _w = null!;
    static IntPtr _handle;

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "OK   " : "FAIL ") + name);
        if (!ok) _failed++;
    }

    static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static bool Until(Func<bool> done, int ms = 6000)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.ElapsedMilliseconds < ms) Wait(20);
        return done();
    }

    static void Focus()
    {
        if (_w.IsActive) return;
        _w.Activate();
        Wait(150);
        if (!_w.IsActive) { _skipped++; throw new InvalidOperationException("pəncərə fokusu itirdi (istifadəçi başqa pəncərədədir)"); }
    }

    static void Type(string text, int pause = 35)
    {
        foreach (var c in text)
        {
            Focus();
            PostMessage(_handle, 0x102, (IntPtr)c, (IntPtr)1);
            Wait(pause);
        }
    }

    static void Press(Key key, ModifierKeys mods = ModifierKeys.None)
    {
        Focus();
        var old = new byte[256];
        GetKeyboardState(old);
        var state = new byte[256];
        if (mods.HasFlag(ModifierKeys.Control)) state[0x11] = state[0xA2] = 0x80;
        if (mods.HasFlag(ModifierKeys.Shift)) state[0x10] = state[0xA0] = 0x80;
        if (mods.HasFlag(ModifierKeys.Alt)) state[0x12] = state[0xA4] = 0x80;
        SetKeyboardState(state);   // yalnız bu axının vəziyyəti

        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        long info = 1 | (long)MapVirtualKey(vk, 0) << 16;
        if (key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End) info |= 1 << 24;
        var alt = mods == ModifierKeys.Alt;
        if (alt) info |= 1 << 29;
        PostMessage(_handle, alt ? 0x104u : 0x100u, (IntPtr)vk, (IntPtr)info);
        Wait(50);
        PostMessage(_handle, alt ? 0x105u : 0x101u, (IntPtr)vk, (IntPtr)(info | 1L << 30 | 1L << 31));
        Wait(50);
        SetKeyboardState(new byte[256]);
        Wait(60);
    }

    /// <summary>Öz prosesimizin açdığı sualı cavablandırır.</summary>
    static void AnswerNextDialog(int answer)
    {
        Task.Run(async () =>
        {
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(50);
                var box = FindWindow("#32770", Brand.Product);
                if (box == IntPtr.Zero) continue;
                GetWindowThreadProcessId(box, out var process);
                if (process != Environment.ProcessId) continue;
                PostMessage(box, 0x111, (IntPtr)answer, IntPtr.Zero);   // WM_COMMAND
                return;
            }
        });
    }

    public static int Run(string folder)
    {
        var thread = new Thread(() =>
        {
            try { Scenario(folder); }
            catch (Exception e) { Check(false, e.Message); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return _failed;
    }

    static string Text => _w.Editor.Box.Text;
    static bool Listed => _w.Editor.Completion.IsOpen;

    static void Set(string text)
    {
        _w.Editor.Box.Text = text;
        _w.Editor.Box.CaretIndex = text.Length;
        _w.Editor.Box.Focus();
        Wait(100);
    }

    static void Scenario(string folder)
    {
        var dir = Path.Combine(folder, "keys " + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        _w = new MainWindow();
        _w.Show();
        _w.Activate();
        _handle = new WindowInteropHelper(_w).Handle;
        Wait(3000);
        var first = _w.Current;

        // tamamlama
        Type("Cons");
        Check(Until(() => Listed), "yazanda siyahı özü açıldı");
        Press(Key.Tab);
        Check(Text == "Console", "Tab seçdi: " + Text);
        Type(".");
        Check(Until(() => Listed), "nöqtədən sonra siyahı");
        Type("WriteLi");
        Until(() => Listed);
        Press(Key.Enter);
        Check(Text == "Console.WriteLine", "Enter seçdi: " + Text);
        Press(Key.Z, ModifierKeys.Control);
        Check(Text == "Console.WriteLi", "Ctrl+Z seçimi geri aldı: " + Text);

        Set("");
        Type("int");
        Wait(700);
        Press(Key.Enter);
        Check(Text == "int\r\n", "tam yazılmış sözdə Enter yeni sətirdir: " + Text);

        Set("var s = \"a\";\r\ns");
        Type(".");
        Until(() => Listed);
        Press(Key.Enter);
        Check(Text.EndsWith("s.\r\n"), "nöqtədən dərhal sonra Enter heç nə seçmir");

        Set("var s = \"a\";\r\ns");
        Type(".");
        Until(() => Listed);
        Press(Key.Down);
        var chosen = ((Sezryn.Analysis.Completion.CompletionItem)((ListBoxItem)_w.Editor.Completion.List.SelectedItem).Tag).Label;
        Press(Key.Enter);
        Check(Text.EndsWith("s." + chosen), "↓ + Enter seçdi: " + chosen);

        Set("var b = new ");
        Type("StringBui");
        Until(() => Listed);
        Press(Key.Tab);
        Check(Text.StartsWith("using System.Text;\r\n") && Text.EndsWith("new StringBuilder"), "tip using ilə birlikdə əlavə olundu: " + Text);
        Press(Key.Z, ModifierKeys.Control);
        Check(Text == "var b = new StringBui", "bir Ctrl+Z ikisini də geri aldı: " + Text);

        Set("");
        Type("Cons");
        Until(() => Listed);
        Press(Key.Escape);
        Check(!Listed && Text == "Cons", "Esc siyahını bağladı");
        Press(Key.Space, ModifierKeys.Control);
        Check(Until(() => Listed) && Text == "Cons", "Ctrl+Space açdı");
        Press(Key.Escape);

        Set("");
        Type("Cons", 5);
        Until(() => Listed);
        Press(Key.Back);
        Check(Text == "Con" && Until(() => Listed), "sürətli yazı və Backspace");
        Press(Key.Escape);

        // mətn qəfil qısalanda gələn sürüşmə açıq siyahını bağlamamalıdır
        Set(string.Concat(Enumerable.Repeat("int a = 1;\r\n", 200)));
        _w.Editor.Box.ScrollToEnd();
        Wait(200);
        Set("Conso");
        Press(Key.Space, ModifierKeys.Control);
        Check(Until(() => Listed), "uzun mətndən sonra Ctrl+Space açıq qalır");
        Press(Key.Escape);
        Set(string.Concat(Enumerable.Repeat("int a = 1;\r\n", 200)) + "Cons");
        Until(() => Listed);
        Press(Key.Space, ModifierKeys.Control);
        Until(() => Listed);
        _w.Editor.Box.ScrollToHome();
        Wait(400);
        Check(!Listed, "söz ekrandan çıxanda siyahı bağlanır");

        Set("");
        Type("// Cons");
        Wait(700);
        Check(!Listed, "şərhdə siyahı açılmır");

        Set("Consol.WriteLine(1);");
        _w.Editor.Box.CaretIndex = 3;
        Until(() => _w.Editor.Problems.Count > 0);
        Press(Key.Enter, ModifierKeys.Alt);
        Check(Text == "Console.WriteLine(1);", "Alt+Enter klaviaturadan düzəltdi: " + Text);

        Set("Consol.WriteLine(1);");
        Until(() => _w.Editor.Problems.Count > 0);
        Press(Key.F8);
        Check(Text == "Console.WriteLine(1);", "F8 klaviaturadan");

        // axtarış
        Set("ad = 1\r\nAd = 2\r\nadlar = 3\r\nad = 4");
        _w.Editor.Box.CaretIndex = 0;
        Press(Key.F, ModifierKeys.Control);
        Check(_w.Finder.IsOpen && _w.Finder.Query.IsKeyboardFocused, "Ctrl+F açdı");
        Type("ad");
        Check(_w.Finder.Count.Text == "1 / 4", "say: " + _w.Finder.Count.Text);
        Check(!Listed, "axtarış xanasında tamamlama çıxmır");
        Press(Key.Enter);
        Check(_w.Finder.Count.Text == "2 / 4" && _w.Editor.Box.SelectionStart == 8, "Enter növbəti");
        Press(Key.Enter, ModifierKeys.Shift);
        Check(_w.Finder.Count.Text == "1 / 4", "Shift+Enter əvvəlki");
        Press(Key.F3);
        Check(_w.Finder.Count.Text == "2 / 4", "F3");
        Press(Key.F3, ModifierKeys.Shift);
        Check(_w.Finder.Count.Text == "1 / 4", "Shift+F3");
        _w.Finder.WordButton.IsChecked = true;
        _w.Finder.WordButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(_w.Finder.Count.Text.EndsWith("/ 3"), "tam söz: " + _w.Finder.Count.Text);

        Press(Key.H, ModifierKeys.Control);
        _w.Finder.With.Focus();
        Type("name");
        Press(Key.Enter);
        Check(Text.StartsWith("name = 1\r\nAd = 2"), "Enter birini əvəz etdi: " + Text);
        Check(_w.Finder.With.IsKeyboardFocused, "fokus əvəz xanasında qaldı");
        Press(Key.Enter, ModifierKeys.Control | ModifierKeys.Alt);
        Check(Text == "name = 1\r\nname = 2\r\nadlar = 3\r\nname = 4", "hamısını əvəz etdi: " + Text);
        Press(Key.Escape);
        Check(!_w.Finder.IsOpen && _w.Editor.Box.IsKeyboardFocused, "Esc axtarışı bağladı, fokus redaktorda");
        Press(Key.Z, ModifierKeys.Control);
        Check(Text.StartsWith("name = 1\r\nAd = 2"), "bir Ctrl+Z hamısını geri aldı");

        var watch = Stopwatch.StartNew();
        Set(string.Concat(Enumerable.Repeat("int köhnə = 1;\r\n", 5000)));
        _w.Finder.WordButton.IsChecked = false;
        Press(Key.H, ModifierKeys.Control);
        _w.Finder.Query.Text = "köhnə";
        _w.Finder.With.Text = "yeni";
        _w.Finder.With.Focus();
        watch.Restart();
        Press(Key.Enter, ModifierKeys.Control | ModifierKeys.Alt);
        Check(!Text.Contains("köhnə") && watch.ElapsedMilliseconds < 4000, $"5000 əvəzləmə: {watch.ElapsedMilliseconds} ms");
        Press(Key.Escape);

        // tablar
        Set("birinci tab");
        Press(Key.T, ModifierKeys.Control);
        Check(_w.Documents.Count == 2 && Text == "", "Ctrl+T yeni tab");
        var second = _w.Current;
        Type("ikinci");
        Check(Text == "ikinci", $"yeni tabda yazmaq (mətn “{Text}”, fokus {_w.Editor.Box.IsKeyboardFocused})");
        Press(Key.Escape);
        Press(Key.Tab, ModifierKeys.Control);
        Check(_w.Current == first && Text == "birinci tab", "Ctrl+Tab keçdi, mətn qorundu");
        Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
        Check(_w.Current == second && Text == "ikinci", $"Ctrl+Shift+Tab qayıtdı (tab {_w.Documents.IndexOf(_w.Current)}, mətn “{Text}”)");
        Press(Key.Z, ModifierKeys.Control);
        Check(Text != "ikinci" && first.Text == "birinci tab", "hər tabın öz undo-su");
        Type("x");
        Press(Key.Escape);
        AnswerNextDialog(2);   // Ləğv
        Press(Key.W, ModifierKeys.Control);
        Wait(500);
        Check(_w.Documents.Count == 2, "saxlanmamış tab: Ləğv saxladı");
        AnswerNextDialog(7);   // Xeyr
        Press(Key.W, ModifierKeys.Control);
        Wait(700);
        Check(_w.Documents.Count == 1 && _w.Current == first, "saxlanmamış tab: Xeyr bağladı");
        Set("");

        // çoxlu kursor: Ctrl+Alt+↓ ilə üç kursor, yazı/silmə/End hamısında, bir Ctrl+Z; Ctrl+D təkrarları seçir
        _w.Current.Language = Sezryn.Analysis.Lang.Python;
        var carets = _w.Editor.Carets;
        Set("a = 1\r\nb = 2\r\nc = 3\r\n");
        _w.Editor.Box.CaretIndex = 0;
        Press(Key.Down, ModifierKeys.Control | ModifierKeys.Alt);
        Press(Key.Down, ModifierKeys.Control | ModifierKeys.Alt);
        Check(carets.Count == 3, $"Ctrl+Alt+↓ iki kursor əlavə etdi ({carets.Count})");
        Type("x");
        Check(Text == "xa = 1\r\nxb = 2\r\nxc = 3\r\n", $"üç kursorda yazı: “{Text}”");
        Press(Key.Back);
        Press(Key.End);
        Type(";");
        Check(Text == "a = 1;\r\nb = 2;\r\nc = 3;\r\n", $"Backspace və End hamısında: “{Text}”");
        Press(Key.Z, ModifierKeys.Control);
        Check(Text == "a = 1\r\nb = 2\r\nc = 3\r\n" && carets.Count == 1, $"bir Ctrl+Z üç sətrin “;”-ni geri aldı, kursorlar sıfırlandı: “{Text}”");
        Set("foo bar foo baz foo");
        _w.Editor.Box.CaretIndex = 1;
        Press(Key.D, ModifierKeys.Control);
        Press(Key.D, ModifierKeys.Control);
        Press(Key.D, ModifierKeys.Control);
        Check(carets.Count == 3 && carets.Selections.All(s => s.Length == 3), $"Ctrl+D üç “foo” seçdi ({carets.Count})");
        Type("qux");
        Check(Text == "qux bar qux baz qux", $"seçimlər əvəz olundu: “{Text}”");
        Press(Key.Escape);
        Check(carets.Count == 1, "Esc əlavə kursorları sildi");

        // minimap: klik minimapda görünən sətri redaktorun ortasına gətirir (fayl sığmırsa minimap da mütənasib sürüşür)
        Set(string.Concat(Enumerable.Range(0, 3000).Select(i => $"x{i} = {i}\r\n")));
        _w.Editor.Box.ScrollToHome();
        Wait(300);
        var map = _w.Editor.Minimap;
        var target = map.FirstLine() + (int)((map.ActualHeight - 4) / 2);
        map.Jump(map.ActualHeight - 4);
        Wait(300);
        int top = _w.Editor.Box.GetFirstVisibleLineIndex(), bottom = _w.Editor.Box.GetLastVisibleLineIndex();
        Check(map.IsVisible && top > 0 && top <= target && target <= bottom, $"minimapda {target}-ci sətrə klik: görünən {top}–{bottom}");
        _w.Editor.Box.ScrollToEnd();
        Wait(300);
        Check(map.FirstLine() + (int)(map.ActualHeight / 2) >= 2999, $"faylın sonunda minimap da sonu göstərir (ilk sətri {map.FirstLine()})");
        Set("");

        // qatlama: blok sol kənardakı işarə ilə (əsl siçan mesajı) bağlanır, kursor içəri girəndə açılır
        _w.Current.Language = Sezryn.Analysis.Lang.CSharp;
        Set("class A\r\n{\r\n    void M()\r\n    {\r\n        int a = 1;\r\n        int b = 2;\r\n    }\r\n    int Z;\r\n}\r\n");
        Wait(800);
        var editor = _w.Editor;
        var method = editor.Folding.AllFoldings.FirstOrDefault(f => f.StartOffset == Text.IndexOf("{\r\n        int"));
        Check(method != null && !editor.FoldGenerator.Connected, "qatlama blokları tapıldı, menecer TextView-ya qoşulmayıb");
        var view = editor.Box.TextArea.TextView;
        var lines = view.VisualLines.Count;
        var margin = editor.Box.TextArea.LeftMargins.OfType<ICSharpCode.AvalonEdit.Folding.FoldingMargin>().First();
        var marker = Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(margin)).Select(i => VisualTreeHelper.GetChild(margin, i) as UIElement)
            .FirstOrDefault(m => m?.GetType().GetField("FoldingSection", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(m) == method);
        if (marker != null)
        {
            // əsl siçan mesajını WPF bəzən ekrandakı kursorun yerinə görə yönləndirir, kursoru isə test tərpətmir:
            // klik sol kənarın öz hadisə yolu ilə (Preview tunel, sonra MouseDown) göndərilir
            var time = Environment.TickCount;
            marker.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, time, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent });
            marker.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, time, MouseButton.Left) { RoutedEvent = UIElement.MouseDownEvent });
            Wait(400);
        }
        Check(marker != null && method!.IsFolded && editor.FoldGenerator.Connected && view.VisualLines.Count == lines - 3,
            $"kliklə blok bağlandı, 3 sətir gizləndi ({lines} → {view.VisualLines.Count}, işarə {marker != null}, bağlı {method?.IsFolded}, qoşulu {editor.FoldGenerator.Connected})");
        editor.Box.CaretIndex = 0;
        Type("x");
        Check(Text.StartsWith("xclass") && method!.IsFolded, "blokdan kənarda yazmaq onu açmır");
        editor.Box.CaretIndex = Text.IndexOf("int a");
        Wait(500);
        Check(!method!.IsFolded && !editor.FoldGenerator.Connected && view.VisualLines.Count == lines, "kursor blokun içinə girəndə açıldı, menecer yenə ayrıldı");
        Set("");

        // minify olunmuş tək sətir: quyruq gizlənir, əvvəlində yazmaq sürətlidir, kursor ora girəndə açılır
        _w.Current.Language = Sezryn.Analysis.Lang.JavaScript;
        var minified = "var a=1;" + string.Concat(Enumerable.Range(0, 40000).Select(i => $"f{i}(\"s{i}\");"));
        watch.Restart();
        Set(minified);
        Wait(300);
        var opened = watch.ElapsedMilliseconds;
        var tail = editor.Folding.AllFoldings.FirstOrDefault(f => f.StartOffset == Sezryn.Editor.TokenColorizer.MaxColumns);
        Check(tail is { IsFolded: true } && opened < 3000, $"{minified.Length:N0} simvolluq sətir {opened} ms-də açıldı, quyruğu gizləndi: {tail?.Title}");
        var times = new List<double>();
        for (var i = 0; i < 15; i++)
        {
            var one = Stopwatch.StartNew();
            editor.Box.Document.Insert(4, "x");
            editor.Box.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            times.Add(one.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        Check(times[7] < 40 && tail!.IsFolded, $"uzun sətrin əvvəlində hərf: median {times[7]:0.0} ms");
        editor.Box.CaretIndex = Text.Length - 3;
        Wait(300);
        Check(!tail!.IsFolded, "kursor gizli hissəyə girəndə açıldı");
        Set("");

        // böyük HTML: yazarkən tam skan yoxdur, dəqiq tokenlər fasilədən sonra fondan gəlir
        _w.Current.Language = Sezryn.Analysis.Lang.Html;
        var html = string.Concat(Enumerable.Repeat("<div class=\"a\"><!-- şərh --><p>mətn</p><style>p { color: red; }</style></div>\r\n", 2000));
        Set(html);
        editor.Box.CaretIndex = html.Length / 2 - html.Length / 2 % 80 + 5;
        Type("<b x=\"");
        var typed = Text;
        Wait(600);
        Check(Text == typed && editor.Tokens.SequenceEqual(Sezryn.Analysis.Lexer.Scan(Text, Sezryn.Analysis.Lang.Html)),
            $"böyük HTML-də ({Text.Length} simvol) tokenlər fasilədən sonra tam skanla eynidir");
        Set("");

        // layihədə iki tab
        string Put(string name, string text)
        {
            var path = Path.Combine(dir, name);
            File.WriteAllText(path, text);
            return path;
        }
        Put("Demo.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>");
        var model = Put("Musteri.cs", "namespace Demo;\npublic class Musteri\n{\n}\n");
        var use = Put("Hesabat.cs", "namespace Demo;\npublic class Hesabat\n{\n    void Yaz(Musteri m)\n    {\n        \n    }\n}\n");
        _w.Open(model, use);
        Check(_w.Documents.Count == 2, "iki fayl açıldı, boş tab əvəz olundu");
        Check(!_w.Current.Editor.Box.CanUndo, "açılan faylda undo boşdur");
        _w.Open(model);
        Check(_w.Documents.Count == 2 && _w.Current.FilePath == Path.GetFullPath(model), "açıq fayl təkrar açılmır");

        _w.Editor.Box.CaretIndex = Text.IndexOf('{') + 1;
        _w.Editor.Box.Focus();
        Wait(150);
        Press(Key.Enter);
        Type("public string AdSoyad => \"Elvin Həsənov\";", 8);
        Press(Key.Escape);
        Press(Key.Tab, ModifierKeys.Control);
        _w.Editor.Box.CaretIndex = Text.IndexOf("        \r\n", StringComparison.Ordinal) + 8;
        Wait(150);
        Type("Console.WriteLine(m.Ad", 25);
        Check(Until(() => Listed), "digər tabın saxlanmamış üzvü siyahıda");
        Shot(Path.Combine(folder, "editor-completion.png"));
        var typedSoFar = Text;
        var keep = _w.Editor.Box.CaretIndex;
        Press(Key.Escape);
        _w.Editor.Box.CaretIndex = keep - 2;
        Press(Key.Space, ModifierKeys.Control);
        if (Until(() => Listed)) Shot(Path.Combine(folder, "editor-completion-long.png"));
        Press(Key.Escape);
        _w.Editor.Box.CaretIndex = keep;
        Press(Key.Space, ModifierKeys.Control);
        Check(Until(() => Listed) && Text == typedSoFar, "Ctrl+Space söz sonunda yenidən açdı");
        Press(Key.Tab);
        Type(");");
        Check(Text.Contains("m.AdSoyad);"), "saxlanmamış üzv seçildi");
        Check(Until(() => _w.Current.Found is { } found && found.Count == 0), "analiz də saxlanmamış tabı görür");

        var use2 = _w.Current;
        var before = Text;
        Press(Key.H, ModifierKeys.Control);
        _w.Finder.Query.Text = "Musteri";
        Wait(400);
        Shot(Path.Combine(folder, "editor-search.png"));
        Press(Key.Escape);
        Check(Text == before, "axtarış mətni dəyişmir");

        Press(Key.S, ModifierKeys.Control | ModifierKeys.Alt);
        Check(File.ReadAllText(model).Contains("AdSoyad") && File.ReadAllText(use).Contains("AdSoyad"), "Ctrl+Alt+S hamısını saxladı");
        Check(!File.ReadAllText(use).Contains("\r\n"), "LF sətir sonu qorundu");

        File.AppendAllText(use, "// kənardan\n");
        var refresh = typeof(MainWindow).GetMethod("Returned", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        refresh.Invoke(_w, null);
        Check(use2.Text.Contains("kənardan"), "kənarda dəyişən təmiz fayl yeniləndi");

        _w.Editor.Box.CaretIndex = Text.Length;
        Type("//");
        File.AppendAllText(use, "// yenə\n");
        refresh.Invoke(_w, null);
        Check(!use2.Text.Contains("yenə"), "dəyişdirilmiş tab kənar dəyişikliklə silinmədi");
        AnswerNextDialog(7);
        Press(Key.S, ModifierKeys.Control);
        Wait(500);
        Check(File.ReadAllText(use).Contains("yenə"), "kənar dəyişiklik sorğusuz əzilmədi");

        AnswerNextDialog(7);
        _w.Close();
        Wait(800);
    }

    static void Shot(string path)
    {
        Wait(300);
        var root = (FrameworkElement)_w.Content;
        var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(_w.Background, null, area);
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None }, null, area);
            if (_w.Editor.Completion.View is { IsOpen: true, Child: FrameworkElement child } popup)
            {
                var at = _w.Editor.Box.TranslatePoint(popup.PlacementRectangle.BottomLeft, root);
                child.UpdateLayout();
                var size = child.RenderSize;
                var dpi = VisualTreeHelper.GetDpi(child);
                // popup ayrıca HWND-dir: əsl ölçüdə öz bitmap-ı
                var own = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
                own.Render(child);
                Console.WriteLine($"popup {size.Width:0}x{size.Height:0}, dpi {dpi.DpiScaleX}");
                Check(size.Height >= 35, "tamamlama pəncərəsinin hündürlüyü oxunaqlıdır");
                dc.DrawImage(own, new Rect(at, size));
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

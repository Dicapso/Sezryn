using System.Reflection;
using System.Text;
using System.Windows.Threading;
using Sezryn;
using Sezryn.Analysis;
using Sezryn.Editor;

/// <summary>Çöküşdən bərpa, normal bağlanma, son fayllar, kodlaşdırmanın qorunması və şrift ayarı. Ayrı qovluqda işləyir.</summary>
static class SessionTest
{
    static int _failed;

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

    static void MarkClean(MainWindow w)
    {
        foreach (var doc in w.Documents)
        {
            typeof(Document).GetProperty("Saved")!.SetValue(doc, doc.Text);
            typeof(Document).GetProperty("Dirty")!.SetValue(doc, false);
        }
    }

    static object? Call(MainWindow w, string method, params object[] args) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, args);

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
        Console.WriteLine(_failed == 0 ? "SESSİYA KEÇDİ" : $"SESSİYA: {_failed} səhv");
        return _failed;
    }

    static void Scenario(string folder)
    {
        var state = Path.GetFullPath(Path.Combine(folder, "state " + Guid.NewGuid().ToString("N")[..6]));
        Directory.CreateDirectory(state);
        Settings.Persist = true;
        Settings.Root = Session.Root = state;
        Settings.Load();
        Session.Claim();
        Check(Session.Owned, "sessiya bu prosesə məxsusdur");
        var sessionFile = Path.Combine(state, "session.json");

        var a = Path.Combine(state, "a.py");
        byte[] original = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("x = 1\nprint(x)\n")];
        File.WriteAllBytes(a, original);

        var w = new MainWindow(a);
        w.Show();
        Wait(1500);
        Check(w.Current.FilePath == a, "fayl açıldı");
        Check(w.Current.Format == "UTF-16 LE BOM · LF", "kodlaşdırma tanındı: " + w.Current.Format);
        Check(Settings.Current.Recent.FirstOrDefault() == a, "son fayllar siyahısına düşdü");

        w.Editor.Box.Text = "x = 2\r\nprint(x)\r\n";
        w.Editor.Box.CaretIndex = 4;
        Call(w, "New");
        w.Current.Language = Lang.Python;
        w.Editor.Box.Text = "print('adsız')";
        Wait(2600);   // sessiya yazı dayanandan 2 saniyə sonra yazılır

        var backup = Session.Load();
        Check(backup is { Clean: false, Tabs.Count: 2 } && backup.Tabs[0].Text == "x = 2\r\nprint(x)\r\n" && backup.Tabs[1] is { Path: null, Text: "print('adsız')" },
            "işləyərkən saxlanmamış mətn diskə yazıldı");
        Check(File.ReadAllBytes(a).SequenceEqual(original), "fayl özü dəyişmədi");

        // çöküşü yamsılayırıq: ehtiyat nüsxə qalır, pəncərə düzgün bağlanmır
        var crash = File.ReadAllText(sessionFile);
        MarkClean(w);
        w.Close();
        Check(Session.Load() is { Clean: true, Tabs.Count: 1 } clean && clean.Tabs[0] is { Path: not null, Text: null },
            "normal bağlananda yalnız fayl yolu qalır, mətn yox");
        File.WriteAllText(sessionFile, crash);

        var w2 = new MainWindow();
        w2.Show();
        Wait(1500);
        var restored = w2.Documents.FirstOrDefault(d => d.FilePath == a);
        Check(w2.Documents.Count == 2, "iki tab bərpa olundu: " + w2.Documents.Count);
        Check(restored is { Dirty: true, Text: "x = 2\r\nprint(x)\r\n" }, "faylın saxlanmamış mətni qayıtdı");
        Check(restored?.Editor.Box.CaretIndex == 4, "kursor yerində: " + restored?.Editor.Box.CaretIndex);
        Check(w2.Documents.Any(d => d is { FilePath: null, Text: "print('adsız')", Language: Lang.Python }), "adsız tab dili ilə qayıtdı");
        Check(w2.Notice?.Contains("bərpa olundu") == true, "bərpa bildirişi göstərildi: " + w2.Notice);

        Call(w2, "Save", restored!, false);
        var saved = File.ReadAllBytes(a);
        Check(saved.Take(2).SequenceEqual(new byte[] { 0xFF, 0xFE }) && Encoding.Unicode.GetString(saved, 2, saved.Length - 2) == "x = 2\nprint(x)\n",
            "saxlayanda UTF-16 BOM və LF qorundu");

        var next = Settings.Current.Copy();
        next.FontFamily = "Courier New";
        next.FontSize = 20;
        Settings.Apply(next);
        Check(w2.Editor.Box.FontSize == 20 && w2.Editor.Box.FontFamily.Source == "Courier New", "şrift ayarı açıq redaktora tətbiq olundu");
        Check(File.ReadAllText(Path.Combine(state, "settings.json")).Contains("Courier New"), "ayarlar diskə yazıldı");

        next = Settings.Current.Copy();
        next.TabSize = 3;   // icazəsiz dəyər 4-ə düşür
        next.WordWrap = true;
        next.ShowWhitespace = true;
        Settings.Apply(next);
        var o = w2.Editor.Box;
        Check(o.Options.IndentationSize == 4 && o.WordWrap && o.Options.ShowSpaces && o.Options.ShowTabs, "tab ölçüsü, bükmə və boşluqlar tətbiq olundu");
        next = Settings.Current.Copy();
        next.TabSize = 2;
        next.WordWrap = next.ShowWhitespace = false;
        Settings.Apply(next);
        Check(o.Options.IndentationSize == 2 && !o.WordWrap && !o.Options.ShowSpaces, "ayarlar geri qaytarıldı");
        Check(w2.Editor.Minimap.Visibility == System.Windows.Visibility.Visible, "minimap susmaya görə görünür");
        next = Settings.Current.Copy();
        next.ShowMinimap = false;
        Settings.Apply(next);
        Check(w2.Editor.Minimap.Visibility == System.Windows.Visibility.Collapsed, "minimap ayarla gizlənir");

        MarkClean(w2);
        w2.Close();
    }
}

using System.Diagnostics;
using System.Windows.Threading;
using Sezryn;
using Sezryn.Analysis;
using Sezryn.Analysis.Completion;

/// <summary>Düşmən kod, real skriptlərdə təsadüfi mövqelər və böyük faylda yazı gecikməsi.</summary>
static class RobustnessTests
{
    public static async Task<int> Run(string folder, string[] files)
    {
        var failed = 0;
        void Check(bool ok, string name)
        {
            Console.WriteLine((ok ? "OK   " : "FAIL ") + name);
            if (!ok) failed++;
        }

        var dir = Path.Combine(folder, "hostile " + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        var marker = Path.Combine(dir, "ICRA-OLUNDU.txt").Replace('\\', '/');
        var py = $"open('{marker}', 'w').write('x')\n";
        // standart modul adlı tələ faylı
        File.WriteAllText(Path.Combine(dir, "json.py"), py);
        File.WriteAllText(Path.Combine(dir, "tele.py"), py);
        var js = $"require('fs').writeFileSync('{marker}', 'x');\n";
        File.WriteAllText(Path.Combine(dir, "tele.js"), js);

        foreach (var (lang, name, text) in new[]
        {
            (Lang.Python, "a.py", py + "import json, tele\nclass M:\n    @property\n    def x(self):\n        " + py + "m = M()\njson."),
            (Lang.Python, "b.py", "import tele\ntele."),
            (Lang.Python, "c.py", py + "from tele import "),
            (Lang.JavaScript, "a.js", js + "const t = require('./tele.js');\nt."),
            (Lang.JavaScript, "b.js", js + "const o = { get x() { " + js.Trim() + " } };\no."),
        })
        {
            var path = Path.Combine(dir, name);
            await Completer.Complete(text, lang, path, text.Length, false, default);
            await Engine.AnalyzeFile(text, lang, path);
        }
        Check(!File.Exists(marker), "tamamlama və analiz istifadəçi kodunu icra etmir");

        var random = new Random(5);
        int calls = 0, broken = 0;
        var scripts = files.Where(f => f.EndsWith(".py") || f.EndsWith(".js")).ToList();
        foreach (var file in scripts)
        {
            var text = File.ReadAllText(file);
            if (text.Length < 10) continue;
            for (var i = 0; i < 3; i++)
            {
                var dot = text.IndexOf('.', random.Next(text.Length));
                var at = i == 0 || dot < 0 ? random.Next(text.Length) : dot + 1;
                calls++;
                try { await Completer.Complete(text, file.EndsWith(".py") ? Lang.Python : Lang.JavaScript, file, at, false, default); }
                catch (Exception e)
                {
                    if (++broken < 6) Console.WriteLine($"   {Path.GetFileName(file)}@{at}: {e.Message}");
                }
            }
        }
        Check(broken == 0, $"real skriptlərdə {calls} tamamlama, {broken} xəta");

        if (files.FirstOrDefault(f => f.EndsWith(".cs")) is { } big)
        {
            var thread = new Thread(() =>
            {
                var w = new MainWindow(big);
                w.Show();
                void Pump(int ms)
                {
                    var frame = new DispatcherFrame();
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                    timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                    timer.Start();
                    Dispatcher.PushFrame(frame);
                }
                Pump(5000);
                var box = w.Editor.Box;
                var original = box.Text;
                box.CaretIndex = original.Length / 2;
                var costs = new List<double>();
                for (var i = 0; i < 40; i++)
                {
                    var watch = Stopwatch.StartNew();
                    var at = box.SelectionStart;
                    box.SelectedText = "x";
                    box.Select(at + 1, 0);
                    box.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);   // çəkilmə daxil
                    costs.Add(watch.Elapsed.TotalMilliseconds);
                    Pump(20);
                }
                costs.Sort();
                Check(costs[20] < 40, $"böyük faylda hərf: {original.Split('\n').Length} sətir, median {costs[20]:0.0} ms, p95 {costs[38]:0.0} ms");
                // düzüm geri qalanda çəkilmə çökməsin
                var lines = original.Replace("\r\n", "\n").Split('\n');
                for (var round = 0; round < 12; round++)
                {
                    box.ScrollToEnd();
                    Pump(30);
                    box.Text = string.Join("\r\n", lines.Take(lines.Length / (round % 4 + 2)));
                    Pump(30);
                    box.Text = original;
                    Pump(round % 3 * 20 + 1);
                }
                Check(true, "mətn kəskin qısalıb uzananda çəkilmə çökmür");
                box.Text = original;   // saxlamadan, təmiz bağlanır
                w.Close();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
        }
        return failed;
    }
}

using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sezryn;
using Sezryn.Analysis;
using Sezryn.Analysis.Sql;

/// <summary>Serversiz: SQL rejimi, alət zolağı və nəticə cədvəli (saxta nəticə ilə) görüntü və yoxlama.</summary>
static class SqlUiTest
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

    static void Scenario(string folder)
    {
        var file = Path.Combine(folder, "hesabat.sql");
        File.WriteAllText(file, "-- Müştəri hesabatı\r\nSELCT u.Id, u.Ad, COUNT(o.Id) AS Sifarish\r\nFROM dbo.Users u\r\nLEFT JOIN Orders o ON o.UserId = u.Id\r\nWHERE u.Silinib = NULL\r\nGROUP BY u.Id, u.Ad;\r\n");
        var w = new MainWindow(file) { Height = 820 };
        w.Show();
        w.Activate();
        Wait(3500);

        Check(w.Current.Language == Lang.Sql, "faylın uzantısından SQL tanındı");
        var bar = typeof(MainWindow).GetField("_sqlBar", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(w) as UIElement;
        Check(bar?.Visibility == Visibility.Visible, "SQL alət zolağı görünür");
        Check(w.Editor.Problems.Any(p => p.Message.Contains("SELCT")) && w.Editor.Problems.Any(p => p.Message.Contains("IS NULL")), "serversiz SQL yoxlaması işləyir: " + string.Join("; ", w.Editor.Problems.Select(p => p.Message)));

        var result = new SqlBatchResult { Elapsed = TimeSpan.FromMilliseconds(42) };
        var table = new DataTable();
        table.Columns.Add("Id", typeof(object));
        table.Columns.Add("Ad", typeof(object));
        table.Columns.Add("Sifarish", typeof(object));
        table.Columns.Add("u.Qeyd [köhnə]", typeof(object));
        table.Rows.Add(1, "Elvin Həsənov", 12, DBNull.Value);
        table.Rows.Add(2, "Rauf Quliyev", 3, "VIP");
        table.Rows.Add(3, "Kamran Əliyev", 0, new byte[] { 0xDE, 0xAD });
        result.Tables.Add(table);
        result.Messages.Add(("(3 sətir)", false));
        w.Current.LastResult = result;
        Sezryn.Execution.SqlKernel.Show(result, w.Current.Output);
        w.Results.Show(Sezryn.Editor.ResultsPanel.Page.Output);
        Wait(800);
        var grid = w.Current.Output.Grids[0];
        var cells = grid.ItemsSource is DataView view ? view.Count : -1;
        Check(cells == 3 && grid.Columns.Count == 4, $"nəticə cədvəli: {cells} sətir, {grid.Columns.Count} sütun");
        Check((string)grid.Columns[3].Header == "u.Qeyd [köhnə]", "nöqtə və mötərizəli sütun adı");

        Save(w, Path.Combine(folder, "sql-ui.png"));
        w.Results.Show(Sezryn.Editor.ResultsPanel.Page.Problems);
        w.Current.LastResult = null;
        typeof(Sezryn.Editor.Document).GetProperty("Saved")!.SetValue(w.Current, w.Current.Text);
        typeof(Sezryn.Editor.Document).GetProperty("Dirty")!.SetValue(w.Current, false);
        w.Close();
    }

    static void Save(Window w, string path)
    {
        var root = (FrameworkElement)w.Content;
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

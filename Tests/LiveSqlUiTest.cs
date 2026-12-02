using System.Data;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sezryn;
using Sezryn.Analysis.Sql;

/// <summary>Əsl pəncərədə real serverə F5: nəticə cədvəli, mesajlar, canlı yoxlama altxətti.</summary>
static class LiveSqlUiTest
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

    public static int Run(string folder, string server)
    {
        var thread = new Thread(() =>
        {
            // real tətbiqdəki kimi: async davamlar UI axınına qayıtsın
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try { Scenario(folder, server); }
            catch (Exception e) { Check(false, e.ToString()); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return _failed;
    }

    static void Scenario(string folder, string server)
    {
        var file = Path.Combine(folder, "canli.sql");
        File.WriteAllText(file, "SELECT u.Ad, u.Emial, SUM(o.Mebleg) AS Cem\r\nFROM dbo.Users u\r\nLEFT JOIN dbo.Orders o ON o.UserId = u.Id\r\nGROUP BY u.Ad, u.Email;\r\nPRINT N'Hesabat hazırdır';\r\n");
        var w = new MainWindow(file) { Height = 820 };
        w.Show();
        w.Activate();
        Wait(2500);

        var session = new SqlSession(new SqlProfile { Server = server, Database = "SezrynDemo", TrustCertificate = true });
        var connect = session.Connect(CancellationToken.None);
        while (!connect.IsCompleted) Wait(50);
        w.Current.Sql = session;
        typeof(MainWindow).GetMethod("ShowSqlBar", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, null);
        typeof(MainWindow).GetMethod("Schedule", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, null);
        for (var i = 0; i < 100 && !w.Editor.Problems.Any(p => p.Message.Contains("Emial")); i++) Wait(50);
        Check(w.Editor.Problems.Any(p => p.Message.Contains("Emial") && p.Fixes.Any(f => f.Edits[0].Text == "Email")), "canlı sxemlə “Emial” altından xətt çəkildi, Email təklif edildi");

        w.Editor.Apply(Sezryn.Analysis.TextEdits.SafeEdits(w.Editor.Problems));
        Check(w.Current.Text.Contains("u.Email, SUM"), "F8 düzəltdi");

        var f5 = w.InputBindings.OfType<KeyBinding>().First(b => b.Key == Key.F5);
        ((RoutedCommand)f5.Command).Execute(null, w);
        for (var i = 0; i < 200 && w.Current.LastResult == null; i++) Wait(50);
        var result = w.Current.LastResult;
        Check(result != null && result.Tables.Count == 1 && result.Tables[0].Rows.Count == 3, $"F5 real nəticə qaytardı ({result?.Tables.FirstOrDefault()?.Rows.Count} sətir)");
        Check(result?.Messages.Any(m => m.Text == "Hesabat hazırdır") == true, "PRINT mesajı gəldi");
        Wait(600);
        Check(w.Current.Output.Grids.LastOrDefault()?.Items.Count == 3, "nəticə proqramın içində, Çıxış panelində göstərildi");
        Save(w, Path.Combine(folder, "sql-live.png"));
        for (var i = 0; i < 60 && w.Current.Found == null; i++) Wait(50);
        Console.WriteLine("     F8-dən sonra qalan: " + string.Join(" | ", (w.Current.Found ?? new()).Select(p => p.Message)));

        typeof(Sezryn.Editor.Document).GetProperty("Saved")!.SetValue(w.Current, w.Current.Text);
        typeof(Sezryn.Editor.Document).GetProperty("Dirty")!.SetValue(w.Current, false);
        w.Close();

        var dialog = new Sezryn.Editor.ConnectionDialog(null);
        dialog.Show();
        Wait(800);
        var box = Find<ComboBox>((DependencyObject)dialog.Content);
        Check(box?.Text.Length > 0, $"qoşulma pəncərəsi: server = {box?.Text}");
        var editor = box?.Template.FindName("PART_EditableTextBox", box) as TextBox;
        Check(editor is { IsVisible: true } && editor.Text == box!.Text, $"server xanası yazıla bilir və görünür: “{editor?.Text}”");
        if (editor != null)
        {
            editor.Focus();
            editor.Text = @".\SQLEXPRESS";
            Wait(100);
            Check(box!.Text == @".\SQLEXPRESS", "yazılan server adı ComboBox-a keçir");
            editor.Text = @"(localdb)\MSSQLLocalDB";
        }
        var password = Find<PasswordBox>((DependencyObject)dialog.Content);
        Check(password is { IsEnabled: false, Opacity: < 1 }, "Windows girişində parol xanası sönük görünür");
        Save(dialog, Path.Combine(folder, "sql-dialog.png"));
        dialog.Close();
    }

    static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (Find<T>(child) is { } nested) return nested;
        }
        return null;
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

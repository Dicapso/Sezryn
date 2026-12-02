using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Sezryn;
using Sezryn.Analysis;
using Sezryn.Analysis.Sql;

/// <summary>İstifadəçinin yolu: yeni tab, dil siyahıdan SQL, master-ə qoşulma, klaviaturadan yazı və icra.</summary>
static class ReproSqlTest
{
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);

    static MainWindow _w = null!;
    static IntPtr _handle;

    static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static void Type(string text)
    {
        foreach (var c in text) { PostMessage(_handle, 0x102, (IntPtr)c, (IntPtr)1); Wait(15); }
        Wait(100);
    }

    static void Press(Key key, ModifierKeys mods = ModifierKeys.None)
    {
        var state = new byte[256];
        if (mods.HasFlag(ModifierKeys.Control)) state[0x11] = state[0xA2] = 0x80;
        if (mods.HasFlag(ModifierKeys.Shift)) state[0x10] = state[0xA0] = 0x80;
        SetKeyboardState(state);
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        long info = 1 | (long)MapVirtualKey(vk, 0) << 16;
        PostMessage(_handle, 0x100, (IntPtr)vk, (IntPtr)info);
        Wait(60);
        PostMessage(_handle, 0x101, (IntPtr)vk, (IntPtr)(info | 1L << 30 | 1L << 31));
        Wait(60);
        SetKeyboardState(new byte[256]);
        Wait(100);
    }

    public static int Run(string server)
    {
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try { Scenario(server); }
            catch (Exception e) { Console.WriteLine("XƏTA " + e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return 0;
    }

    static void Scenario(string server)
    {
        _w = new MainWindow();
        _w.Show();
        _w.Activate();
        _handle = new WindowInteropHelper(_w).Handle;
        Wait(2500);

        var langs = (ComboBox)typeof(MainWindow).GetField("_langs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(_w)!;
        langs.SelectedIndex = (int)Lang.Sql;
        Wait(300);

        // ConnectionDialog-un etdiyi kimi
        var session = new SqlSession(new SqlProfile { Server = server, Database = "master", TrustCertificate = true });
        var connect = session.Connect(CancellationToken.None);
        while (!connect.IsCompleted) Wait(50);
        _w.Current.Sql = session;
        typeof(MainWindow).GetMethod("ShowSqlBar", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(_w, null);

        _w.Editor.Box.Focus();
        Type("SELECT name, database_id FROM sys.databases");
        string Report(string step)
        {
            var r = _w.Current.LastResult;
            var status = ((TextBlock)typeof(MainWindow).GetField("_status", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(_w)!).Text;
            return $"{step}: nəticə={(r == null ? "yox" : $"{r.Tables.Count} dəst, {r.Tables.FirstOrDefault()?.Rows.Count} sətir, mesaj={string.Join(" / ", r.Messages.Select(m => m.Text))}")} | panel görünür={_w.Results.ShowingOutput} sətir={_w.Current.Output.Grids.LastOrDefault()?.Items.Count} | status={status} | mətn=“{_w.Current.Text.Replace("\r\n", "⏎")}”";
        }

        Press(Key.Enter, ModifierKeys.Control);
        Wait(1500);
        Console.WriteLine(Report("Ctrl+Enter"));
        Press(Key.Enter, ModifierKeys.Shift);
        Wait(1500);
        Console.WriteLine(Report("Shift+Enter"));
        Press(Key.F5);
        Wait(2500);
        Console.WriteLine(Report("F5"));

        Press(Key.A, ModifierKeys.Control);
        Type("CREATE TABLE #t (Id INT); INSERT #t VALUES (1),(2); SELECT * FROM #t;");
        Press(Key.F5);
        Wait(2500);
        Console.WriteLine(Report("F5 cədvəl"));

        Press(Key.A, ModifierKeys.Control);
        Type("selct 1");
        Wait(2500);
        Console.WriteLine("canlı yoxlama: " + string.Join(" | ", _w.Editor.Problems.Select(p => p.Message)));

        foreach (var d in _w.Documents)
        {
            typeof(Sezryn.Editor.Document).GetProperty("Saved")!.SetValue(d, d.Text);
            typeof(Sezryn.Editor.Document).GetProperty("Dirty")!.SetValue(d, false);
        }
        _w.Close();
    }
}

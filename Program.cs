using System.Windows;

namespace Sezryn;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Brand.MoveOldSettings();
        Log.Prune();
        Settings.Persist = true;
        Settings.Load();
        Session.Claim();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception x) Log.Error(x, "AppDomain");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception, "Task");
            e.SetObserved();
        };
        var app = new Application();
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Error(e.Exception, "UI");
            MessageBox.Show($"{e.Exception.Message}\n\nTəfərrüat: {Log.Folder}", $"{Brand.Product}: xəta");
            e.Handled = true;
        };
        app.Run(new MainWindow(args));
    }
}

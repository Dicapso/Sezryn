namespace Sezryn;

/// <summary>Xətaları %LOCALAPPDATA%\Korbelyn\Sezryn\logs\ qovluğuna yazır. Gün başına bir fayl, son 14 gün saxlanır.</summary>
public static class Log
{
    static readonly object Gate = new();
    const int KeepDays = 14;

    public static string Folder => Path.Combine(Brand.Local, "logs");

    public static void Error(Exception e, string where) => Write("XƏTA", $"{where}: {e}");

    public static void Info(string message) => Write("INFO", message);

    static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var file = Path.Combine(Folder, $"{DateTime.Now:yyyy-MM-dd}.log");
                File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Köhnə log fayllarını silir. Açılışda bir dəfə çağırılır.</summary>
    public static void Prune()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (var f in Directory.EnumerateFiles(Folder, "*.log"))
                if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-KeepDays)) File.Delete(f);
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
}

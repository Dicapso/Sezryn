using System.Text.Json;

namespace Sezryn;

/// <param name="Path">null: adsız tab.</param>
/// <param name="Text">Yalnız saxlanmamış mətn üçün; saxlanmış faylın mətni diskdən oxunur.</param>
public sealed record SessionTab(string? Path, string? Text, int Language, int Caret, double Scroll, bool Notebook, bool Active);

/// <param name="Clean">false: proqram düzgün bağlanmayıb (çöküş, enerji kəsilməsi).</param>
public sealed record SessionState(bool Clean, List<SessionTab> Tabs);

/// <summary>
/// Açıq tablar: %LOCALAPPDATA%\Korbelyn\Sezryn\session.json.
/// İşləyərkən saxlanmamış mətn də yazılır ki, çöküşdən sonra itməsin; normal bağlananda yalnız tablar qalır.
/// Bir neçə Sezryn pəncərəsi açıqdırsa, sessiyanı yalnız birincisi idarə edir.
/// </summary>
public static class Session
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    static Mutex? _owner;

    /// <summary>Testlər üçün: başqa qovluq və ayrı mutex (açıq Sezryn-ə toxunmasın).</summary>
    internal static string? Root { get; set; }
    static string Folder => Root ?? Brand.Local;
    static string FilePath => Path.Combine(Folder, "session.json");

    /// <summary>Bu proses sessiyanın sahibidir (ilk açılan Sezryn).</summary>
    public static bool Owned { get; private set; }

    public static void Claim()
    {
        if (!Settings.Persist || _owner != null) return;
        var name = @"Local\Korbelyn.Sezryn.Session" + (Root == null ? "" : "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Root.ToLowerInvariant())))[..16]);
        _owner = new Mutex(true, name, out var created);
        Owned = created;
    }

    public static SessionState? Load()
    {
        if (!Owned) return null;
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<SessionState>(File.ReadAllText(FilePath)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Error(e, "session.json oxunmadı");
            return null;
        }
    }

    public static void Save(SessionState state)
    {
        if (!Owned) return;
        try
        {
            Directory.CreateDirectory(Folder);
            Atomic.Write(FilePath, JsonSerializer.Serialize(state, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error(e, "session.json yazılmadı"); }
    }
}

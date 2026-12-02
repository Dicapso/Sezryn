using System.Text.Json;

namespace Sezryn;

/// <summary>İstifadəçi ayarları və son açılan fayllar: %APPDATA%\Korbelyn\Sezryn\settings.json.</summary>
public sealed class Settings
{
    public static readonly string[] MonoFonts = ["Consolas", "Cascadia Mono", "Cascadia Code", "Lucida Console", "Courier New"];
    const int MaxRecent = 15;

    public string FontFamily { get; set; } = "Consolas";
    public double FontSize { get; set; } = 16;
    /// <summary>Açılışda əvvəlki tabları və (çöküşdən sonra) saxlanmamış mətni qaytar.</summary>
    public bool RestoreSession { get; set; } = true;
    /// <summary>Tab və avtomatik girinti üçün boşluq sayı.</summary>
    public int TabSize { get; set; } = 4;
    public bool WordWrap { get; set; }
    public bool ShowWhitespace { get; set; }
    public bool ShowMinimap { get; set; } = true;
    public List<string> Recent { get; set; } = new();

    /// <summary>Yalnız Program.Main true edir: testlər istifadəçinin ayarlarını və sessiyasını oxumur, yazmır.</summary>
    public static bool Persist { get; set; }
    public static Settings Current { get; private set; } = new();
    /// <summary>Şrift dəyişəndə açıq redaktorlar yenilənir.</summary>
    public static event Action? Changed;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    /// <summary>Testlər üçün başqa qovluq.</summary>
    internal static string? Root { get; set; }
    static string Folder => Root ?? Brand.Roaming;
    static string FilePath => Path.Combine(Folder, "settings.json");

    public static void Load()
    {
        if (!Persist) return;
        try
        {
            if (File.Exists(FilePath)) Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Error(e, "settings.json oxunmadı, susmaya görə ayarlar işlədilir");
            Current = new();
        }
        Current.Normalize();
    }

    void Normalize()
    {
        if (!MonoFonts.Contains(FontFamily)) FontFamily = MonoFonts[0];
        FontSize = Math.Clamp(FontSize, 10, 36);
        if (TabSize is not (2 or 4 or 8)) TabSize = 4;
        Recent = Recent.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxRecent).ToList();
    }

    public static void Apply(Settings next)
    {
        next.Normalize();
        Current = next;
        Save();
        Changed?.Invoke();
    }

    public static void AddRecent(string path)
    {
        Current.Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Current.Recent.Insert(0, path);
        if (Current.Recent.Count > MaxRecent) Current.Recent.RemoveRange(MaxRecent, Current.Recent.Count - MaxRecent);
        Save();
    }

    public static void Save()
    {
        if (!Persist) return;
        try
        {
            Directory.CreateDirectory(Folder);
            Atomic.Write(FilePath, JsonSerializer.Serialize(Current, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error(e, "settings.json yazılmadı"); }
    }

    public Settings Copy() => new()
    {
        FontFamily = FontFamily, FontSize = FontSize, RestoreSession = RestoreSession, TabSize = TabSize, WordWrap = WordWrap,
        ShowWhitespace = ShowWhitespace, ShowMinimap = ShowMinimap, Recent = Recent.ToList(),
    };
}

static class Atomic
{
    /// <summary>Yazı ortada kəsilsə (enerji, çöküş) köhnə fayl korlanmamış qalır.</summary>
    public static void Write(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, true);
    }
}

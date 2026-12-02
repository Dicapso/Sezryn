using Sezryn;

/// <summary>Köhnə ORBYN ayarlarının KORBELYN qovluğuna köçməsi (müvəqqəti qovluqlarda).</summary>
static class BrandTest
{
    public static int Run(string folder)
    {
        var failed = 0;
        void Check(bool ok, string name)
        {
            Console.WriteLine((ok ? "OK   " : "FAIL ") + name);
            if (!ok) failed++;
        }

        var root = Path.Combine(folder, "brand " + Guid.NewGuid().ToString("N")[..6]);
        string roaming = Path.Combine(root, "Roaming"), local = Path.Combine(root, "Local");
        Directory.CreateDirectory(Path.Combine(roaming, "ORBYN", "Sezryn"));
        Directory.CreateDirectory(Path.Combine(local, "ORBYN", "Sezryn"));
        File.WriteAllText(Path.Combine(roaming, "ORBYN", "Sezryn", "connections.json"), "[{\"Server\":\"(localdb)\\\\MSSQLLocalDB\"}]");
        File.WriteAllText(Path.Combine(local, "ORBYN", "Sezryn", "ps-commands.json"), "[\"Get-Item\"]");
        Directory.CreateDirectory(Path.Combine(local, "ORBYN", "BaşqaProqram"));

        Brand.MoveOldSettings(roaming, local);
        Check(File.ReadAllText(Path.Combine(roaming, "Korbelyn", "Sezryn", "connections.json")).Contains("MSSQLLocalDB"), "SQL bağlantıları yeni qovluğa köçdü");
        Check(!Directory.Exists(Path.Combine(roaming, "ORBYN")), "boş qalan ORBYN qovluğu silindi");
        Check(File.Exists(Path.Combine(local, "Korbelyn", "Sezryn", "ps-commands.json")), "PowerShell keşi köçdü");
        Check(Directory.Exists(Path.Combine(local, "ORBYN", "BaşqaProqram")), "ORBYN altındakı başqa qovluğa toxunulmadı");

        // ikinci açılış: köçürmə təkrarlanmır, yeni ayarlar əzilmir
        Directory.CreateDirectory(Path.Combine(roaming, "ORBYN", "Sezryn"));
        File.WriteAllText(Path.Combine(roaming, "ORBYN", "Sezryn", "connections.json"), "köhnə");
        Brand.MoveOldSettings(roaming, local);
        Check(File.ReadAllText(Path.Combine(roaming, "Korbelyn", "Sezryn", "connections.json")).Contains("MSSQLLocalDB"), "mövcud yeni ayarlar köhnə ilə əzilmir");
        Check(Brand.Company == "KORBELYN SYSTEMS" && typeof(Brand).Assembly.GetManifestResourceNames().All(n => !n.Contains("orbyn", StringComparison.OrdinalIgnoreCase)), "proqramda ORBYN resursu qalmayıb");
        return failed;
    }
}

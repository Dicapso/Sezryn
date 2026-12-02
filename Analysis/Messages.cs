using System.Text.RegularExpressions;

namespace Sezryn.Analysis;

public static class Messages
{
    static readonly Dictionary<string, string> Az = new()
    {
        ["CS1002"] = "Nöqtəli vergül (;) çatışmır",
        ["CS1003"] = "{0} gözlənilirdi",
        ["CS1010"] = "Sətir dırnağı bağlanmayıb",
        ["CS1012"] = "Tək dırnaqda yalnız bir simvol ola bilər",
        ["CS1026"] = "Bağlayan ) çatışmır",
        ["CS1513"] = "Bağlayan } çatışmır",
        ["CS1514"] = "Açan { çatışmır",
        ["CS1525"] = "Burada {0} ola bilməz",
        ["CS1001"] = "Burada ad yazılmalıdır",
        ["CS0103"] = "{0} adı tapılmadı",
        ["CS0246"] = "{0} tipi tapılmadı",
        ["CS1061"] = "{0} tipində {1} yoxdur",
        ["CS0117"] = "{0} daxilində {1} yoxdur",
        ["CS0029"] = "{0} tipi {1} tipinə çevrilmir",
        ["CS0266"] = "{0} tipi {1} tipinə açıq çevrilməlidir",
        ["CS0128"] = "{0} artıq elan edilib",
        ["CS0161"] = "{0}: bütün yollar dəyər qaytarmır",
        ["CS0165"] = "{0} dəyər verilmədən istifadə olunur",
        ["CS0168"] = "{0} elan edilib, amma istifadə olunmur",
        ["CS0219"] = "{0} dəyər alıb, amma istifadə olunmur",
        ["CS0664"] = "Kəsr ədədin şəkilçisi çatışmır",
        ["CS1503"] = "Arqument {1} tipindədir, {2} lazımdır",
        ["CS7036"] = "{0} üçün arqument verilməyib",
        ["CS0122"] = "{0} bu yerdən əlçatan deyil",
        ["CS0234"] = "{0} adı {1} daxilində yoxdur",
        ["CS1501"] = "{0} metodunun belə sayda arqument alan variantı yoxdur",
        ["CS8600"] = "null ola bilən dəyər null olmayan tipə yazılır",
        ["CS8602"] = "Dəyər burada null ola bilər",
        ["CS8603"] = "Metod null qaytara bilər",
        ["CS8604"] = "{0} arqumenti null ola bilər",
        ["CS5001"] = "Proqramın başlanğıc nöqtəsi (Main) yoxdur",
    };

    public static string CSharp(string id, string english)
    {
        if (!Az.TryGetValue(id, out var text)) return $"{english} ({id})";
        var args = Regex.Matches(english, "'([^']*)'").Select(m => $"“{m.Groups[1].Value}”").ToList();
        if (id == "CS1503") args.Insert(0, "");
        for (var i = 0; i < args.Count; i++) text = text.Replace($"{{{i}}}", args[i]);
        return $"{text} ({id})";
    }
}

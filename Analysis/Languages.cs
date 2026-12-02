namespace Sezryn.Analysis;

/// <summary>Dillərin adları və fayl uzantıları bir yerdə.</summary>
public static class Languages
{
    public record Info(Lang Lang, string Name, string[] Extensions);

    // sıra Lang enum-u ilə eynidir (dil siyahısı indekslə işləyir)
    public static readonly Info[] All =
    {
        new(Lang.CSharp, "C#", new[] { ".cs" }),
        new(Lang.Python, "Python", new[] { ".py", ".pyw" }),
        new(Lang.JavaScript, "JavaScript", new[] { ".js", ".mjs", ".cjs" }),
        new(Lang.Json, "JSON", new[] { ".json" }),
        new(Lang.Sql, "SQL", new[] { ".sql" }),
        new(Lang.PowerShell, "PowerShell", new[] { ".ps1", ".psm1", ".psd1" }),
        new(Lang.Xml, "XML / XAML", new[] { ".xml", ".xaml", ".csproj", ".props", ".targets", ".config", ".resx", ".svg", ".xsd", ".nuspec", ".manifest" }),
        new(Lang.Html, "HTML", new[] { ".html", ".htm" }),
        new(Lang.Css, "CSS", new[] { ".css" }),
    };

    public static Info Get(Lang lang) => All[(int)lang];

    public static Lang? ForExtension(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return All.FirstOrDefault(l => l.Extensions.Contains(extension))?.Lang;
    }

    public static string OpenFilter =>
        "Dəstəklənən fayllar|" + string.Join(';', All.SelectMany(l => l.Extensions).Select(e => "*" + e)) + "|"
        + string.Join('|', All.Select(l => $"{l.Name}|{string.Join(';', l.Extensions.Select(e => "*" + e))}"));

    public static bool IsMarkup(Lang lang) => lang is Lang.Xml or Lang.Html;
}

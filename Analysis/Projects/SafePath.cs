using System.Xml;
using System.Xml.Linq;

namespace Sezryn.Analysis.Projects;

/// <summary>
/// Layihə faylları etibarsız girişdir. Şəbəkə yolu açılmır (NTLM sızması),
/// XML-də DTD və xarici obyekt qəbul edilmir.
/// </summary>
static class SafePath
{
    public static string? Local(string baseDir, string value)
    {
        value = value.Trim().Replace('/', '\\');
        if (value.Length == 0 || value.StartsWith(@"\\") || value.StartsWith(@"\??\")) return null;
        try
        {
            var full = Path.GetFullPath(Path.Combine(baseDir, value));
            if (full.Length < 3 || !char.IsAsciiLetter(full[0]) || full[1] != ':' || full.IndexOf(':', 2) >= 0) return null;
            if (new DriveInfo(full[..1]).DriveType is DriveType.Network or DriveType.NoRootDirectory) return null;
            // keçidi açmadan hədəfinə baxırıq: \\server NTLM sızdırır
            for (var part = full; part is { Length: > 3 }; part = Path.GetDirectoryName(part))
            {
                if (part.IndexOfAny(new[] { '*', '?' }) < 0 && LeavesMachine(part)) return null;
            }
            return full;
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { return null; }
    }

    public static bool LeavesMachine(string path)
    {
        try
        {
            if (new FileInfo(path).LinkTarget is not { } target) return false;
            return target.StartsWith(@"\\") || target.StartsWith(@"\??\UNC", StringComparison.OrdinalIgnoreCase)
                   || (Path.IsPathRooted(target) && char.IsAsciiLetter(target[0]) && new DriveInfo(target[..1]).DriveType == DriveType.Network);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static XDocument Xml(string file)
    {
        using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }

    public static string Stamp(string file)
    {
        var info = new FileInfo(file);
        return info.Exists ? $"{file}|{info.LastWriteTimeUtc.Ticks}|{info.Length}" : $"{file}|-";
    }
}

using System.Globalization;
using System.Text;

namespace Sezryn.Editor;

/// <summary>Faylın kodlaşdırmasını tanıyır və saxlayanda eynisini işlədir.</summary>
public static class TextFile
{
    /// <summary>BOM-suz və UTF-8 olmayan fayllar üçün: sistemin köhnə (ANSI) kod səhifəsi.</summary>
    public static Encoding Legacy { get; } = CreateLegacy();

    static Encoding CreateLegacy()
    {
        // .NET-də 125x kod səhifələri yalnız bu provayderlə gəlir
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var page = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
        return Strict(Encoding.GetEncoding(page is 0 or 65001 ? 1252 : page));
    }

    public static Encoding Utf8(bool bom) => new UTF8Encoding(bom, true);
    static Encoding Utf16(bool bigEndian, bool bom) => new UnicodeEncoding(bigEndian, bom, true);

    /// <summary>Simvol yazıla bilməyəndə səssizcə "?" qoymaq əvəzinə xəta atır.</summary>
    static Encoding Strict(Encoding e) => Encoding.GetEncoding(e.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

    public static (string Text, Encoding Encoding) Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return (Utf8(true).GetString(bytes, 3, bytes.Length - 3), Utf8(true));
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return (Utf16(false, true).GetString(bytes, 2, bytes.Length - 2), Utf16(false, true));
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return (Utf16(true, true).GetString(bytes, 2, bytes.Length - 2), Utf16(true, true));
        if (LooksUtf16(bytes, out var bigEndian))
        {
            var utf16 = Utf16(bigEndian, false);
            return (utf16.GetString(bytes), utf16);
        }
        if (Array.IndexOf(bytes, (byte)0) >= 0) throw new InvalidDataException("İkili fayl kimi görünür (mətn deyil). Korlanmasın deyə açılmadı.");
        try { return (Utf8(false).GetString(bytes), Utf8(false)); }
        catch (DecoderFallbackException) { }
        try { return (Legacy.GetString(bytes), Legacy); }
        catch (DecoderFallbackException) { throw new InvalidDataException($"Fayl nə UTF-8, nə də {Legacy.WebName} kodlaşdırmasındadır. Korlanmasın deyə açılmadı."); }
    }

    /// <summary>BOM-suz UTF-16: ASCII mətnin hər ikinci baytı sıfır olur.</summary>
    static bool LooksUtf16(byte[] bytes, out bool bigEndian)
    {
        bigEndian = false;
        var n = Math.Min(bytes.Length & ~1, 4096);
        if (n < 4) return false;
        int even = 0, odd = 0;
        for (var i = 0; i < n; i += 2)
        {
            if (bytes[i] == 0) even++;
            if (bytes[i + 1] == 0) odd++;
        }
        var pairs = n / 2;
        if (odd > pairs * 0.4 && even == 0) return true;
        if (even > pairs * 0.4 && odd == 0) { bigEndian = true; return true; }
        return false;
    }

    public static byte[] Encode(string text, Encoding encoding)
    {
        var body = encoding.GetBytes(text);   // yazıla bilməyən simvolda EncoderFallbackException
        var bom = encoding.GetPreamble();
        return bom.Length == 0 ? body : [.. bom, .. body];
    }

    /// <summary>Status sətri üçün qısa ad: "UTF-8", "UTF-8 BOM", "UTF-16 LE", "Windows-1254".</summary>
    public static string Name(Encoding e) => e switch
    {
        UTF8Encoding => e.GetPreamble().Length > 0 ? "UTF-8 BOM" : "UTF-8",
        UnicodeEncoding => (e.CodePage == 1201 ? "UTF-16 BE" : "UTF-16 LE") + (e.GetPreamble().Length > 0 ? " BOM" : ""),
        _ => e.CodePage is >= 1250 and <= 1258 ? $"Windows-{e.CodePage}" : e.WebName,
    };
}

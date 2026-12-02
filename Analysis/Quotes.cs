namespace Sezryn.Analysis;

/// <summary>Bağlanmamış dırnaq: harada bağlamaq lazım olduğunu təklif edir. Bütün dillər üçün.</summary>
static class Quotes
{
    public static List<Problem> Check(string text, Lang lang, List<Token> tokens)
    {
        var found = new List<Problem>();
        foreach (var t in tokens)
        {
            if (t.Kind != Kind.String || Languages.IsMarkup(lang)) continue;
            var value = text.Substring(t.Start, t.Length);
            var quote = value.TrimStart('N', 'n', '@')[0];
            if (quote is not ('"' or '\'' or '`')) continue;
            // üçqat dırnaq (Python, C# xam sətir): yeri bilinmir, yalnız izah
            var triple = lang is Lang.Python or Lang.CSharp && value.StartsWith(new string(quote, 3));
            // C# @"..." və $@"...": tərs xətt qaçırma deyil, dırnaq ikiqat yazılır
            var verbatim = lang == Lang.CSharp && quote == '"' && (t.Start > 0 && text[t.Start - 1] == '@' || t.Start > 1 && text[t.Start - 2] == '@' && text[t.Start - 1] == '$');
            if (!Unclosed(value, quote, lang, t.Start + t.Length == text.Length, verbatim)) continue;

            var eol = text.IndexOfAny(new[] { '\r', '\n' }, t.Start);
            if (eol < 0) eol = text.Length;
            var line = text[t.Start..eol];
            var end = t.Start + line.TrimEnd().Length;
            var fixes = new List<Fix>();
            if (!triple)
            {
                // sondakı ) ; , ] } çox vaxt mətnin yox, kodun hissəsidir: print("salam)
                var before = end;
                while (before > t.Start + 1 && text[before - 1] is ')' or ';' or ',' or ']' or '}' or ' ') before--;
                while (before < end && text[before] == ' ') before++;
                if (before < end && before > t.Start + 1)
                    fixes.Add(new($"“{quote}” əlavə et: …{Tail(text, t.Start, before)}{quote}{text[before..end]}", new[] { new Edit(before, 0, quote.ToString()) }, false));
                if (end > t.Start + 1 || fixes.Count == 0)
                    fixes.Add(new($"Sətrin sonunda “{quote}” əlavə et", new[] { new Edit(end, 0, quote.ToString()) }, false));
            }
            found.Add(new(t.Start, 1, Severity.Error, $"Dırnaq bağlanmayıb: {quote}…{quote} mətni bitmir", fixes)
            {
                Advice = Advice(lang, quote, triple),
                Repair = fixes.Count > 0,
            });
        }
        return found;
    }

    static string Tail(string text, int from, int to) => to - from > 18 ? text[(to - 12)..to] : text[(from + 1)..to];

    static bool Unclosed(string value, char quote, Lang lang, bool toEnd, bool verbatim = false)
    {
        var body = value.TrimStart('N', 'n', '@');
        if (body.Length < 2) return true;
        if (lang is Lang.Python or Lang.CSharp && body.StartsWith(new string(quote, 3))) return !(body.Length >= 6 && body.EndsWith(new string(quote, 3)));
        if (lang is Lang.Sql or Lang.PowerShell || quote == '`')
        {
            // bu dillərdə mətn çox sətirli ola bilər: yalnız fayl sonuna qədər açıq qalanda
            // skaner bağlanmayan mətni faylın sonuna qədər aparır
            return toEnd && body[^1] != quote;
        }
        if (body[^1] != quote) return true;
        if (verbatim) return body.Count(c => c == quote) % 2 == 1;
        var slashes = 0;
        for (var i = body.Length - 2; i > 0 && body[i] == '\\'; i--) slashes++;
        return slashes % 2 == 1;
    }

    static string Advice(Lang lang, char quote, bool triple)
    {
        if (triple) return $"Üçqat dırnaqla ({new string(quote, 3)}) başlayan mətn eyni üçqat dırnaqla bitməlidir.";
        var inside = lang switch
        {
            Lang.Sql => "Mətnin içində tək dırnaq lazımdırsa onu ikiqat yazın: 'O''Brien'.",
            Lang.PowerShell => "Mətnin içində dırnaq lazımdırsa: \"...`\"...\" və ya '...''...'.",
            Lang.CSharp => "Mətnin içində dırnaq lazımdırsa: \"...\\\"...\" və ya @\"...\"\"...\".",
            _ => $"Mətnin içində eyni dırnaq lazımdırsa onu \\{quote} kimi yazın və ya o biri dırnaq növündən istifadə edin.",
        };
        return $"Mətn açan {quote} ilə başlayıb, eyni {quote} ilə bitməlidir. {inside}";
    }
}

/// <summary>Avtomatik düzəlişi olmayan xətalar üçün qısa təlimat.</summary>
static class Advice
{
    public static string? For(Lang lang, string message)
    {
        var m = message.ToLowerInvariant();
        if (m.Contains("bağlanmayıb") || m.Contains("never closed") || m.Contains("missing closing") || m.Contains("unexpected end") || m.Contains("yarımçıq"))
            return "Açılan mötərizənin, dırnağın və ya blokun cütünü uyğun yerə əlavə edin. Rənglənməyə baxın: səhv yerdən sonrakı kod adətən fərqli rənglənir.";
        if (m.Contains("indent") || m.Contains("boşluq"))
            return "Eyni blokdakı sətirlər eyni sayda boşluqla (adətən 4) başlamalıdır. Tab ilə boşluğu qarışdırmayın.";
        if (m.Contains("tanınmır") || m.Contains("tapılmadı") || m.Contains("invalid object name") || m.Contains("yoxdur") || m.Contains("not defined"))
            return "Adın yazılışını yuxarıdakı elanla müqayisə edin (böyük-kiçik hərf də fərqlidir). Yeni addırsa əvvəlcə elan edin, başqa yerdədirsə using/import əlavə edin.";
        if (m.Contains("invalid column name"))
            return "Bu sütun cədvəldə yoxdur. Cədvəlin sütunlarını görmək üçün “ləqəb.” yazıb Ctrl+Space basın.";
        if (m.Contains("sintaksis") || m.Contains("syntax") || m.Contains("unexpected") || m.Contains("incorrect") || m.Contains("gözlənilirdi") || m.Contains("ola bilməz"))
            return "Göstərilən yerə və ondan bir az əvvələ baxın: çox vaxt əvvəlki sətirdə vergül, nöqtəli vergül, iki nöqtə, mötərizə və ya dırnaq unudulur.";
        if (m.Contains("tip") && m.Contains("çevril"))
            return "Dəyərin tipi gözləniləndən fərqlidir. Lazımdırsa açıq çevirin, məsələn int.Parse(...) və ya .ToString().";
        if (m.StartsWith("server:"))
            return "Bu, SQL Server-in öz mesajıdır. Sorğunu Ctrl+Enter ilə hissə-hissə işlədərək səhvin yerini daraldın.";
        return null;
    }
}

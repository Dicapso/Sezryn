namespace Sezryn.Analysis;

public enum Lang { CSharp, Python, JavaScript, Json, Sql, PowerShell, Xml, Html, Css }
public enum Severity { Error, Warning }

public record Edit(int Start, int Length, string Text);

/// <param name="Safe">"Hamısını düzəlt" yalnız Safe düzəlişləri tətbiq edir.</param>
public record Fix(string Title, Edit[] Edits, bool Safe = true);

public record Problem(int Start, int Length, Severity Severity, string Message, List<Fix> Fixes)
{
    public int End => Start + Math.Max(1, Length);
    /// <summary>Necə düzəltmək: avtomatik düzəliş olmayanda xüsusilə vacibdir.</summary>
    public string? Advice { get; init; }
    /// <summary>Analizdə birinci düzəliş virtual tətbiq olunsun (F8 isə toxunmur).</summary>
    public bool Repair { get; init; }
}

public static class TextEdits
{
    public static string Apply(string text, IEnumerable<Edit> edits)
    {
        foreach (var e in edits.OrderByDescending(e => e.Start).ThenByDescending(e => e.Length))
            text = text[..e.Start] + e.Text + text[(e.Start + e.Length)..];
        return text;
    }

    /// <summary>Düzəldilmiş mətndəki mövqeni orijinal mətnə qaytarır.</summary>
    public static int ToOriginal(int pos, IEnumerable<Edit> edits)
    {
        var delta = 0;
        foreach (var e in edits.OrderBy(e => e.Start))
        {
            var start = e.Start + delta;
            if (pos < start) break;
            if (pos < start + e.Text.Length) return e.Start;
            delta += e.Text.Length - e.Length;
        }
        return pos - delta;
    }

    public static List<Edit> SafeEdits(IEnumerable<Problem> problems)
    {
        var chosen = new List<Edit>();
        foreach (var p in problems)
        {
            if (p.Fixes.FirstOrDefault() is not { Safe: true } fix) continue;
            var clash = fix.Edits.Any(a => chosen.Any(b => a.Start == b.Start || (a.Start < b.Start + b.Length && b.Start < a.Start + a.Length)));
            if (!clash) chosen.AddRange(fix.Edits);
        }
        return chosen;
    }
}

public static class Similar
{
    // Damerau-Levenshtein: yerdəyişmə (retrun -> return) bir səhv sayılır
    public static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }

    public static List<string> Best(string word, IEnumerable<string> pool, int count = 4)
    {
        if (word.Length < 2) return new();
        var limit = word.Length <= 4 ? 1 : word.Length <= 8 ? 2 : 3;
        var low = word.ToLowerInvariant();
        return pool.Distinct()
            .Where(w => w != word && w.Length > 1 && Math.Abs(w.Length - word.Length) <= limit)
            .Select(w => (Word: w, Score: Distance(low, w.ToLowerInvariant())))
            .Where(x => x.Score <= limit)
            .OrderBy(x => x.Score).ThenBy(x => Distance(word, x.Word)).ThenBy(x => Math.Abs(x.Word.Length - word.Length))
            .Take(count).Select(x => x.Word).ToList();
    }
}

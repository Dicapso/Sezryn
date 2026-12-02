using System.Collections;
using ICSharpCode.AvalonEdit.Document;
using Sezryn.Analysis;

namespace Sezryn.Editor;

/// <summary>
/// Redaktorun tokenləri. Yazanda yalnız dəyişən yer yenidən skan olunur: skaner köhnə tokenlərlə
/// yenidən üst-üstə düşəndə dayanır, sonrakı tokenlər yerində qalır və mövqeləri tənbəlcəsinə sürüşür
/// (hər hərfdə yüz minlərlə tokeni yenidən yaratmamaq üçün).
/// </summary>
sealed class TokenList : IReadOnlyList<Token>
{
    List<Token> _raw = new();
    /// <summary>Bu indeksdən başlayaraq saxlanan mövqelərə <see cref="_shift"/> əlavə olunur.</summary>
    int _from = int.MaxValue;
    int _shift;

    public int Count => _raw.Count;
    public int Start(int i) => i >= _from ? _raw[i].Start + _shift : _raw[i].Start;
    public int Length(int i) => _raw[i].Length;
    public int End(int i) => Start(i) + _raw[i].Length;
    public Kind KindAt(int i) => _raw[i].Kind;
    public Token this[int i] => i >= _from && _shift != 0 ? _raw[i] with { Start = _raw[i].Start + _shift } : _raw[i];

    public IEnumerator<Token> GetEnumerator()
    {
        for (var i = 0; i < _raw.Count; i++) yield return this[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void Reset(List<Token> tokens)
    {
        _raw = tokens;
        _from = int.MaxValue;
        _shift = 0;
    }

    /// <summary>Gözləyən sürüşməni bütün tokenlərə yazır (qatlama kimi hamısını oxuyan işlərdən əvvəl).</summary>
    public void Materialize()
    {
        if (_shift != 0)
            for (var i = _from; i < _raw.Count; i++) _raw[i] = _raw[i] with { Start = _raw[i].Start + _shift };
        _from = int.MaxValue;
        _shift = 0;
    }

    /// <summary>Sonu <paramref name="pos"/>-dan sonra olan ilk token.</summary>
    public int IndexAfter(int pos)
    {
        int low = 0, high = _raw.Count;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (End(mid) <= pos) low = mid + 1; else high = mid;
        }
        return low;
    }

    int FirstStartingAt(int pos, int low)
    {
        var high = _raw.Count;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (Start(mid) < pos) low = mid + 1; else high = mid;
        }
        return low;
    }

    /// <summary>İlk oxunan pəncərənin ölçüsü (testlər kiçildir ki, pəncərənin böyüməsi də yoxlansın).</summary>
    internal static int Window { get; set; } = 16_384;
    /// <summary>C#-da sətir özündən əvvəlki $ və @ simvollarına baxır: pəncərə bir az əvvəldən başlayır.</summary>
    const int Behind = 64;

    /// <summary>
    /// Bir dəyişiklikdən sonra (<paramref name="text"/> artıq yeni mətndir) tokenləri yeniləyir.
    /// Bütün mətni yox, dəyişikliyin ətrafındakı pəncərəni oxuyur; uyğunluq tapılmasa pəncərə böyüyür.
    /// Rəngi dəyişə bilən aralığı (yeni mövqelərlə) qaytarır.
    /// </summary>
    public (int From, int To) Update(ITextSource text, Lang lang, int offset, int removed, int inserted)
    {
        var delta = inserted - removed;
        var newEnd = offset + inserted;
        // sətrin əvvəlindən: sətri kəsən şərh və ya sətir varsa onun əvvəlindən
        var lineStart = offset == 0 ? 0 : text.LastIndexOf('\n', 0, offset) + 1;
        var k = IndexAfter(lineStart);
        // fayl sonuna qədər açıq qalan sətir/şərh (sonu yeni sətirdədir) yazılanla uzanır
        if (k > 0 && End(k - 1) >= offset) k--;
        var from = k < Count ? Math.Min(lineStart, Start(k)) : lineStart;
        var last = '\0';
        for (var j = k - 1; j >= 0; j--)
            if (KindAt(j) != Kind.Comment) { last = Lexer.LastOf(KindAt(j), text.GetCharAt(Start(j))); break; }

        var length = text.TextLength;
        var origin = Math.Max(0, from - Behind);
        for (var size = Window; ; size *= 4)
        {
            var stop = (int)Math.Min(length, (long)from + size);
            var window = text.GetText(origin, stop - origin);
            var keep = Count;
            var search = k;
            var fresh = Lexer.Scan(window, lang, from - origin, last, w =>
            {
                var start = w.Start + origin;
                // şərhdən sonrakı vəziyyət ondan əvvəlki tokendən asılıdır (JS-də "/"), ona görə şərhdə dayanmırıq;
                // C#-da sətir özündən əvvəlki $ və @ simvollarına baxır: onlarda da dayanmırıq
                if (start < newEnd || w.Start + w.Length >= window.Length && stop < length || w.Kind == Kind.Comment || w.Kind == Kind.Symbol && window[w.Start] is '$' or '@') return false;
                // köhnə mətndə eyni token eyni yerdədirsə, ondan sonrası dəyişməyib.
                // Pəncərənin sonuna toxunan token kəsilmiş ola bilər: onda dayanmırıq.
                var old = start - delta;
                search = FirstStartingAt(old, search);
                if (search < Count && Start(search) == old && Length(search) == w.Length && KindAt(search) == w.Kind)
                {
                    keep = search;
                    return true;
                }
                return false;
            });
            if (keep == Count && stop < length) continue;   // pəncərədə uyğunluq yoxdur: böyüt

            if (keep < Count) fresh.RemoveAt(fresh.Count - 1);
            if (origin != 0)
                for (var i = 0; i < fresh.Count; i++) fresh[i] = fresh[i] with { Start = fresh[i].Start + origin };
            var to = Math.Max(newEnd, fresh.Count > 0 ? fresh[^1].Start + fresh[^1].Length : from);
            Splice(k, keep, fresh, delta);
            return (from, to);
        }
    }

    /// <summary>
    /// Skan etmədən: dəyişikliyə toxunan tokenləri atır, sonrakıları sürüşdürür. Vəziyyətli dillərdə (XML, HTML, CSS)
    /// yazarkən rənglər yerində qalır, dəqiq tokenlər fondakı tam skandan gəlir.
    /// </summary>
    public void Shift(int offset, int removed, int inserted)
    {
        var first = IndexAfter(offset);
        var keep = FirstStartingAt(offset + removed, first);
        Splice(first, keep, new List<Token>(), inserted - removed);
    }

    void Splice(int first, int keep, List<Token> fresh, int delta)
    {
        // sürüşmə sərhədini keep-ə gətir
        if (_shift == 0) _from = keep;
        else if (keep > _from)
            for (; _from < keep; _from++) _raw[_from] = _raw[_from] with { Start = _raw[_from].Start + _shift };
        else
            for (var i = keep; i < _from; i++) _raw[i] = _raw[i] with { Start = _raw[i].Start - _shift };
        _from = keep;

        _raw.RemoveRange(first, keep - first);
        _raw.InsertRange(first, fresh);
        _from = first + fresh.Count;
        _shift += delta;
        if (_from >= _raw.Count || _shift == 0) { _from = int.MaxValue; _shift = 0; }
    }
}

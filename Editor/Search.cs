using System.Text;
using System.Text.RegularExpressions;
using Sezryn.Analysis;

namespace Sezryn.Editor;

public record SearchOptions(bool MatchCase, bool WholeWord, bool UseRegex);

/// <summary>UI-dan asılı olmayan axtarış və əvəzləmə.</summary>
public static class Search
{
    public const int Limit = 50000;

    public sealed class Result
    {
        public List<Edit> Matches { get; } = new();
        public string? Error { get; set; }
        internal List<Match> Raw { get; } = new();
        internal bool UseRegex { get; set; }
    }

    public static Result Find(string text, string query, SearchOptions options)
    {
        var result = new Result { UseRegex = options.UseRegex };
        if (query.Length == 0) return result;

        // regex-də $ \r-dən əvvəl uyğun gəlmir, ona görə \n ilə axtarıb mövqeni qaytarırıq
        var normal = text.Replace("\r\n", "\n");
        var shifts = new List<int>();
        for (int i = 0, at = 0; (i = text.IndexOf("\r\n", i, StringComparison.Ordinal)) >= 0; i += 2, at++) shifts.Add(i - at);
        int Original(int pos)
        {
            var found = shifts.BinarySearch(pos);
            return pos + (found >= 0 ? found : ~found);
        }

        var pattern = options.UseRegex ? query : Regex.Escape(query.Replace("\r\n", "\n"));
        if (options.WholeWord) pattern = $@"(?<!\w)(?:{pattern})(?!\w)";
        var flags = RegexOptions.Multiline | RegexOptions.CultureInvariant | (options.MatchCase ? 0 : RegexOptions.IgnoreCase);
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (Match match in new Regex(pattern, flags, TimeSpan.FromMilliseconds(300)).Matches(normal))
            {
                var start = Original(match.Index);
                result.Matches.Add(new Edit(start, Original(match.Index + match.Length) - start, ""));
                result.Raw.Add(match);
                if (result.Matches.Count >= Limit) { result.Error = $"{Limit}-dən çox nəticə var"; break; }
                if (clock.ElapsedMilliseconds > 1500) { result.Error = "Axtarış çox çəkdi"; break; }
            }
        }
        catch (RegexMatchTimeoutException) { result.Error = "İfadə çox ağırdır"; }
        catch (ArgumentException) { result.Error = "Regex səhvdir"; }
        // yarımçıq nəticə ilə "hamısını əvəz et" olmaz
        if (result.Error != null) { result.Matches.Clear(); result.Raw.Clear(); }
        return result;
    }

    public static Edit Replacement(Result result, int index, string with)
    {
        var match = result.Matches[index];
        var value = result.UseRegex ? result.Raw[index].Result(Unescape(with)) : with;
        return match with { Text = value.Replace("\r\n", "\n").Replace("\n", "\r\n") };
    }

    static string Unescape(string value)
    {
        var result = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length && value[i + 1] is 'n' or 't' or '\\')
                result.Append(value[++i] switch { 'n' => '\n', 't' => '\t', _ => '\\' });
            else result.Append(value[i]);
        }
        return result.ToString();
    }
}

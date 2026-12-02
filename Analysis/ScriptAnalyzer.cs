using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Sezryn.Analysis;

/// <summary>Python və JS kodunu işə salmadan, yalnız parse edərək yoxlayır.</summary>
public static class ScriptAnalyzer
{
    record Item(int Start, int Length, string Message, bool Warning, string[]? Options, bool Safe, string? Title);

    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static string? Find(string exe) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
        .Where(d => Path.IsPathFullyQualified(d.Trim()) && !d.Contains("WindowsApps"))
        .Select(d => Path.Combine(d.Trim(), exe)).FirstOrDefault(File.Exists);

    public static async Task<List<Problem>> Analyze(string text, Lang lang, CancellationToken ct)
    {
        var py = lang == Lang.Python;
        if (Find(py ? "python.exe" : "node.exe") == null) return Failure(py ? "Python tapılmadı" : "Node.js tapılmadı");
        try
        {
            var found = await Invoke<List<Item>>(lang, py ? "analyze.py" : "analyze.js", new { text, code = Mask(text, lang) }, ct);
            return found!.Select(i => new Problem(i.Start, i.Length,
                i.Warning ? Severity.Warning : Severity.Error, i.Message,
                (i.Options ?? Array.Empty<string>()).Select(o =>
                    new Fix(i.Title ?? $"“{o}” ilə əvəz et", new Edit[] { new(i.Start, i.Length, o) }, i.Safe)).ToList())).ToList();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Failure("Analiz 5 saniyəyə bitmədi"); }
        catch (InvalidDataException e) { return Failure("Analiz alınmadı: " + e.Message); }
    }

    /// <summary>Sətir və şərhləri boşluqla əvəz edir.</summary>
    internal static string Mask(string text, Lang lang)
    {
        var code = text.ToCharArray();
        foreach (var t in Lexer.Scan(text, lang).Where(t => t.Kind is Kind.String or Kind.Comment))
            for (var i = t.Start; i < t.Start + t.Length; i++)
                if (code[i] is not ('\r' or '\n')) code[i] = ' ';
        return new string(code);
    }

    internal static async Task<T?> Invoke<T>(Lang lang, string script, object request, CancellationToken ct)
    {
        var py = lang == Lang.Python;
        if (Find(py ? "python.exe" : "node.exe") is not { } exe) return default;

        var folder = Path.Combine(AppContext.BaseDirectory, "Workers");
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var arg in py ? new[] { "-I", "-X", "utf8" } : new[] { "--experimental-vm-modules", "--no-warnings" }) info.ArgumentList.Add(arg);
        info.ArgumentList.Add(Path.Combine(folder, script));

        using var process = Process.Start(info)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(5000);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(request).AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            var json = await output;
            if (process.ExitCode != 0) throw new InvalidDataException((await error).Trim().Split('\n').Last());
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
        }
    }

    static List<Problem> Failure(string message) => new() { new(0, 0, Severity.Warning, message, new()) };
}

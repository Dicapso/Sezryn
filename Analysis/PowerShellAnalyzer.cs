using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Sezryn.Analysis;

/// <summary>Windows PowerShell-in öz parseri ilə. Skript icra olunmur, yalnız AST oxunur.</summary>
public static class PowerShellAnalyzer
{
    record Span(int Start, int Length, string Name, bool Splat);
    record Failure(int Start, int End, string Message, string Id);
    record Result(List<Failure> Errors, List<Span> Commands, List<string> Functions, List<string> Assigned, List<Span> Used);

    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    static readonly HashSet<string> Automatic = new(StringComparer.OrdinalIgnoreCase)
    {
        "_", "PSItem", "args", "input", "this", "true", "false", "null", "PSScriptRoot", "PSCommandPath", "MyInvocation", "PSBoundParameters",
        "Error", "Host", "HOME", "PID", "PWD", "PSVersionTable", "ShellId", "StackTrace", "LASTEXITCODE", "Matches", "ExecutionContext", "OFS",
        "PSCulture", "PSUICulture", "PSHOME", "Profile", "ConfirmPreference", "ErrorActionPreference", "VerbosePreference", "WarningPreference",
        "DebugPreference", "InformationPreference", "ProgressPreference", "WhatIfPreference", "IsWindows", "IsLinux", "IsMacOS", "PSEdition",
        "Event", "EventArgs", "Sender", "EventSubscriber", "SourceArgs", "SourceEventArgs", "foreach", "switch", "NestedPromptLevel",
        "PSDefaultParameterValues", "PSEmailServer", "PSModuleAutoLoadingPreference", "MaximumHistoryCount", "ConsoleFileName", "PSCmdlet",
        "PSSenderInfo", "PSDebugContext", "LastExitCode", "ErrorView", "FormatEnumerationLimit", "PSNativeCommandArgumentPassing", "env",
    };

    static readonly string Shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    static string CacheFile => Path.Combine(Brand.Local, "ps-commands.json");
    static Task<HashSet<string>?>? _commands;
    static readonly object Gate = new();

    /// <summary>Kompüterdəki cmdlet, funksiya və alias adları. İlk dəfə bir neçə saniyə çəkir, sonra keşdən.</summary>
    public static Task<HashSet<string>?> Commands()
    {
        lock (Gate)
        {
            return _commands ??= Task.Run(async () =>
            {
                try
                {
                    if (File.Exists(CacheFile) && File.GetLastWriteTimeUtc(CacheFile) > DateTime.UtcNow.AddDays(-7))
                        return JsonSerializer.Deserialize<List<string>>(await File.ReadAllTextAsync(CacheFile))!.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var names = await Invoke<List<string>>(new { mode = "commands" }, TimeSpan.FromSeconds(60), CancellationToken.None);
                    if (names == null || names.Count == 0) return null;
                    Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
                    await File.WriteAllTextAsync(CacheFile, JsonSerializer.Serialize(names));
                    return names.ToHashSet(StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                {
                    return null;
                }
            });
        }
    }

    public static async Task<List<Problem>> Analyze(string text, CancellationToken ct)
    {
        if (!File.Exists(Shell)) return new() { new(0, 0, Severity.Warning, "Windows PowerShell tapılmadı", new()) };
        var commandsTask = Commands();

        Result? result;
        try { result = await Invoke<Result>(new { mode = "analyze", text }, TimeSpan.FromSeconds(8), ct); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new() { new(0, 0, Severity.Warning, "PowerShell analizi 8 saniyəyə bitmədi", new()) }; }
        catch (InvalidDataException e) { return new() { new(0, 0, Severity.Warning, "PowerShell analizi alınmadı: " + e.Message, new()) }; }
        if (result == null) return new();

        var found = new List<Problem>();
        foreach (var e in result.Errors)
        {
            var start = Math.Clamp(e.Start, 0, text.Length);
            found.Add(new(start, Math.Max(1, Math.Min(e.End, text.Length) - start), Severity.Error, "Sintaksis səhvi: " + e.Message, new()));
        }

        // ad yoxlaması yalnız sintaksis düzgün olanda: yarımçıq kodda AST etibarsızdır
        if (result.Errors.Count == 0)
        {
            await Task.WhenAny(commandsTask, Task.Delay(400, ct));
            var known = commandsTask.IsCompleted ? commandsTask.Result : null;
            if (known != null)
            {
                var own = result.Functions.ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var c in result.Commands)
                {
                    if (known.Contains(c.Name) || own.Contains(c.Name) || c.Name.IndexOfAny(new[] { '.', '\\', '/', ':' }) >= 0 || OnPath(c.Name)) continue;
                    var options = Similar.Best(c.Name, known.Concat(own), 3);
                    if (options.Count == 0) continue;
                    found.Add(new(c.Start, c.Length, Severity.Warning, $"“{c.Name}” əmri tapılmadı",
                        options.Select(o => new Fix($"“{o}” ilə əvəz et", new[] { new Edit(c.Start, c.Length, o) }, options.Count == 1)).ToList()));
                }
            }

            var assigned = result.Assigned.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var dynamic = text.Contains("Set-Variable", StringComparison.OrdinalIgnoreCase) || text.Contains("New-Variable", StringComparison.OrdinalIgnoreCase)
                          || text.Contains("Import-Module", StringComparison.OrdinalIgnoreCase) || text.Contains(". ", StringComparison.Ordinal) && text.Contains(".ps1", StringComparison.OrdinalIgnoreCase);
            if (!dynamic)
            {
                foreach (var v in result.Used)
                {
                    if (v.Name.Contains(':') || Automatic.Contains(v.Name) || assigned.Contains(v.Name)) continue;
                    var options = Similar.Best(v.Name, assigned, 2);
                    if (options.Count == 0) continue;
                    var prefix = v.Splat ? "@" : "$";
                    found.Add(new(v.Start, v.Length, Severity.Warning, $"“{prefix}{v.Name}” dəyişəninə dəyər verilməyib",
                        options.Select(o => new Fix($"“{prefix}{o}” ilə əvəz et", new[] { new Edit(v.Start, v.Length, prefix + o) }, options.Count == 1)).ToList()));
                }
            }
        }
        return found;
    }

    static bool OnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Where(d => Path.IsPathFullyQualified(d.Trim()))
            .Any(d => new[] { ".exe", ".cmd", ".bat", ".com" }.Any(e => File.Exists(Path.Combine(d.Trim(), name + e))));

    static async Task<T?> Invoke<T>(object request, TimeSpan limit, CancellationToken ct)
    {
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Workers", "analyze.ps1"), ct);
        var info = new ProcessStartInfo(Shell)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.Combine(AppContext.BaseDirectory, "Workers"),
        };
        // -EncodedCommand icra siyasətindən asılı deyil; profil yüklənmir
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-NoLogo", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
            info.ArgumentList.Add(arg);

        using var process = Process.Start(info)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(request).AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            var json = await output;
            if (process.ExitCode != 0 || json.Length == 0) throw new InvalidDataException((await error).Trim().Split('\n').FirstOrDefault() ?? "naməlum xəta");
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
        }
    }
}

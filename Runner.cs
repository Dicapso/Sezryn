using System.Diagnostics;
using System.Text;
using Sezryn.Analysis;
using Microsoft.CodeAnalysis;

namespace Sezryn;

/// <summary>Yalnız F5 ilə, ayrıca konsolda işə salır.</summary>
public static class Runner
{
    public static string CommandLine(string exe, string target, string tail = " & echo. & pause") =>
        $"/d /s /c \"chcp 65001>nul & \"{exe}\" \"{target}\"{tail}\"";

    public static string ProjectCommandLine(string dotnet, string csproj, string tail = " & echo. & pause") =>
        $"/d /s /c \"chcp 65001>nul & \"{dotnet}\" run --no-restore --project \"{csproj}\"{tail}\"";

    static string RunProject(Analysis.Projects.ProjectInfo project)
    {
        if (!project.Runnable) return $"{project.Name} kitabxanadır və ya köhnə formatdır, F5 ilə işə düşmür";
        // faylın adı cmd üçün əmrə çevrilməsin
        if (project.FilePath.IndexOfAny(new[] { '"', '%', '&', '^' }) >= 0) return "Layihə yolunda % & ^ simvolu var, işə salınmadı";
        if (ScriptAnalyzer.Find("dotnet.exe") is not { } dotnet) return "dotnet tapılmadı";

        // --no-restore: internetdən heç nə endirilmir
        var line = ProjectCommandLine(dotnet, project.FilePath);
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), line)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(project.FilePath)!,
        });
        return $"{project.Name} yığılıb işə salınır";
    }

    /// <param name="saved">Fayl diskdə redaktordakı ilə eynidir: yerində işə salmaq olar.</param>
    public static string Run(string text, Lang lang, string? path, Analysis.Projects.ProjectInfo? project = null, bool saved = false)
    {
        if (lang is Lang.Xml or Lang.Css) return $"{Languages.Get(lang).Name} işə salınmır, yalnız yoxlanılır";
        if (lang == Lang.Sql) return "SQL sorğusu üçün əvvəl serverə qoşulun";
        // cmd %AD% kimi hissələri dırnaq içində də açır
        var inPlace = saved && path != null && path.IndexOfAny(new[] { '%', '^', '&', '"' }) < 0;
        if (lang == Lang.Html)
        {
            var page = inPlace ? path! : Path.Combine(Path.GetTempPath(), "Sezryn", Guid.NewGuid().ToString("N") + ".html");
            if (!inPlace)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(page)!);
                File.WriteAllText(page, text, new UTF8Encoding(false));
            }
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
            return inPlace ? "Brauzerdə açıldı" : "Saxlanmamış nüsxə brauzerdə açıldı (nisbi şəkil və CSS yolları işləməyə bilər)";
        }
        if (lang == Lang.PowerShell)
        {
            var script = inPlace ? path! : Path.Combine(Path.GetTempPath(), "Sezryn", Guid.NewGuid().ToString("N") + ".ps1");
            if (!inPlace)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(script)!);
                // Windows PowerShell BOM-suz UTF-8-i ANSI kimi oxuyur
                File.WriteAllText(script, text, new UTF8Encoding(true));
            }
            var shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            // Bypass yalnız bu prosesə aiddir, sistemin siyasətini dəyişmir
            var line = $"/d /s /c \"chcp 65001>nul & \"{shell}\" -NoProfile -ExecutionPolicy Bypass -File \"{script}\" & echo. & pause\"";
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), line)
            {
                UseShellExecute = true,
                WorkingDirectory = path != null ? Path.GetDirectoryName(path)! : Path.GetDirectoryName(script)!,
            });
            return "PowerShell konsolunda işə salındı";
        }
        if (project != null && lang == Lang.CSharp) return RunProject(project);
        if (lang == Lang.Json) return "JSON işə salınmır, yalnız yoxlanılır";
        var temp = Path.Combine(Path.GetTempPath(), "Sezryn", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string exe, target;

        if (lang == Lang.CSharp)
        {
            target = Path.Combine(temp, "program.dll");
            var emit = CSharpAnalyzer.Compile(text, true).Emit(target);
            if (!emit.Success)
            {
                var d = emit.Diagnostics.First(x => x.Severity == DiagnosticSeverity.Error);
                return "İşə salınmadı: " + Messages.CSharp(d.Id, d.GetMessage());
            }
            File.WriteAllText(Path.ChangeExtension(target, ".runtimeconfig.json"),
                "{\"runtimeOptions\":{\"tfm\":\"net8.0\",\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"8.0.0\"}}}");
            exe = ScriptAnalyzer.Find("dotnet.exe") ?? "";
        }
        else
        {
            var py = lang == Lang.Python;
            target = Path.Combine(temp, py ? "main.py" : text.Contains("import ") || text.Contains("export ") ? "main.mjs" : "main.js");
            File.WriteAllText(target, text, new UTF8Encoding(false));
            exe = ScriptAnalyzer.Find(py ? "python.exe" : "node.exe") ?? "";
        }
        if (exe.Length == 0) return "İşə salmaq üçün mühit tapılmadı";

        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Process.Start(new ProcessStartInfo(cmd, CommandLine(exe, target))
        {
            UseShellExecute = true,
            WorkingDirectory = path != null ? Path.GetDirectoryName(path)! : temp,
        });
        return "Konsolda işə salındı";
    }
}

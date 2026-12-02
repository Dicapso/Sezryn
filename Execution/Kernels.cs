using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Sezryn.Analysis;
using Sezryn.Analysis.Sql;

namespace Sezryn.Execution;

public record CellRun(string Code, int Number, IOutput Output);

/// <summary>Kodu işə salan mühit. Yalnız istifadəçi "işə sal" basanda çağırılır.</summary>
public interface IKernel : IDisposable
{
    /// <summary>true: dəyişənlər xanalar arasında qalır (Python, JS, PowerShell, SQL sessiyası).</summary>
    bool Stateful { get; }
    Task Run(IReadOnlyList<CellRun> cells, CancellationToken ct);
    void Stop();
    void Restart();
}

public static class Kernels
{
    public static IKernel? For(Lang lang, string? path, Func<SqlSession?> sql) => lang switch
    {
        Lang.Python or Lang.JavaScript or Lang.PowerShell => new ProcessKernel(lang, path),
        Lang.CSharp => new CSharpKernel(path),
        Lang.Sql => new SqlKernel(sql),
        _ => null,
    };
}

/// <summary>Python, Node və PowerShell üçün ayrıca proses; xanalar eyni prosesə göndərilir.</summary>
sealed class ProcessKernel : IKernel
{
    readonly Lang _lang;
    readonly string _dir;
    readonly SemaphoreSlim _gate = new(1, 1);
    Process? _process;
    TaskCompletionSource<bool>? _done;
    IOutput? _output;

    public bool Stateful => true;

    public ProcessKernel(Lang lang, string? path)
    {
        _lang = lang;
        _dir = path != null ? Path.GetDirectoryName(path)! : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
    }

    ProcessStartInfo Start()
    {
        var workers = Path.Combine(AppContext.BaseDirectory, "Workers");
        ProcessStartInfo info;
        if (_lang == Lang.PowerShell)
        {
            info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));
            var script = File.ReadAllText(Path.Combine(workers, "kernel.ps1"));
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-NoLogo", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) }) info.ArgumentList.Add(a);
        }
        else
        {
            var exe = ScriptAnalyzer.Find(_lang == Lang.Python ? "python.exe" : "node.exe")
                      ?? throw new InvalidOperationException(_lang == Lang.Python ? "Python tapılmadı (PATH)" : "Node.js tapılmadı (PATH)");
            info = new ProcessStartInfo(exe);
            if (_lang == Lang.Python) foreach (var a in new[] { "-u", "-X", "utf8" }) info.ArgumentList.Add(a);
            info.ArgumentList.Add(Path.Combine(workers, _lang == Lang.Python ? "kernel.py" : "kernel.js"));
            info.Environment["PYTHONIOENCODING"] = "utf-8";
        }
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
        info.StandardInputEncoding = new UTF8Encoding(false);
        info.StandardOutputEncoding = info.StandardErrorEncoding = Encoding.UTF8;
        info.WorkingDirectory = Directory.Exists(_dir) ? _dir : Path.GetTempPath();
        return info;
    }

    void Ensure()
    {
        if (_process is { HasExited: false }) return;
        _process = Process.Start(Start())!;
        var process = _process;
        _ = Task.Run(() => Read(process));
        _ = Task.Run(async () =>
        {
            string? line;
            while ((line = await process.StandardError.ReadLineAsync()) != null)
            {
                // PowerShell yönləndirilmiş stderr-ə irəliləmə üçün XML yazır
                if (line.StartsWith("#< CLIXML") || line.StartsWith("<Objs ")) continue;
                _output?.Write(OutputKind.Err, line + "\n");
            }
        });
    }

    async Task Read(Process process)
    {
        string? line;
        while ((line = await process.StandardOutput.ReadLineAsync()) != null)
        {
            var output = _output;
            JsonElement message;
            try { message = JsonSerializer.Deserialize<JsonElement>(line); }
            catch (JsonException) { output?.Write(OutputKind.Out, line + "\n"); continue; }
            if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("t", out var type)) { output?.Write(OutputKind.Out, line + "\n"); continue; }
            var text = message.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
            switch (type.GetString())
            {
                case "out": output?.Write(OutputKind.Out, text); break;
                case "err": output?.Write(OutputKind.Err, text); break;
                case "value": output?.Write(OutputKind.Value, text + "\n"); break;
                case "error": output?.Write(OutputKind.Error, text.TrimEnd() + "\n"); break;
                case "input":
                    var answer = output == null ? null : await output.Ask(text);
                    try
                    {
                        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { input = answer }));
                        await process.StandardInput.FlushAsync();
                    }
                    catch (IOException) { }
                    break;
                case "done": _done?.TrySetResult(true); break;
            }
        }
        // proses özü bitdi
        if (_done is { Task.IsCompleted: false } pending)
        {
            _output?.Write(OutputKind.Error, $"Kernel dayandı (çıxış kodu {(process.HasExited ? process.ExitCode : -1)}). Növbəti icrada yenidən başlayacaq.\n");
            pending.TrySetResult(false);
        }
    }

    public async Task Run(IReadOnlyList<CellRun> cells, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            foreach (var cell in cells)
            {
                Ensure();
                _output = cell.Output;
                _done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                await _process!.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { code = cell.Code, cell = cell.Number }));
                await _process.StandardInput.FlushAsync();
                using (ct.Register(() => _done.TrySetCanceled()))
                {
                    try { await _done.Task; }
                    catch (TaskCanceledException) { Stop(); cell.Output.Write(OutputKind.Error, "Dayandırıldı. Kernel yenidən başlayacaq, dəyişənlər silindi.\n"); return; }
                }
            }
        }
        finally { _gate.Release(); }
    }

    public void Stop()
    {
        try { if (_process is { HasExited: false }) _process.Kill(true); } catch (InvalidOperationException) { }
        _process = null;
        _done?.TrySetCanceled();
    }

    public void Restart() => Stop();
    public void Dispose() => Stop();
}

/// <summary>
/// C# üçün dəyişənləri saxlayan mühit yoxdur: xanalar bir proqramda birləşdirilib yenidən icra olunur,
/// çıxış nişanlarla öz xanasına bölünür. Hər icrada əvvəlki xanalar da yenidən işləyir.
/// </summary>
sealed class CSharpKernel : IKernel
{
    const string Marker = "\u0001SEZRYN-XANA:";
    readonly string? _path;
    Process? _process;

    public bool Stateful => false;

    public CSharpKernel(string? path) => _path = path;

    public async Task Run(IReadOnlyList<CellRun> cells, CancellationToken ct)
    {
        var program = new StringBuilder();
        foreach (var cell in cells)
        {
            var tree = CSharpSyntaxTree.ParseText(cell.Code);
            // tip elanından sonra üst səviyyə ifadə olmaz: nişanı yalnız ifadə ilə başlayan xanaya qoyuruq
            var statements = tree.GetRoot().ChildNodes().FirstOrDefault(n => n is not UsingDirectiveSyntax) is GlobalStatementSyntax;
            if (statements) program.Append($"System.Console.Out.Flush(); System.Console.WriteLine(\"{Marker}{cell.Number}\");\r\n");
            program.Append(cell.Code).Append("\r\n");
        }

        var compilation = CSharpAnalyzer.Compile(program.ToString(), true)
            // proqramın formasından asılı olmayaraq UTF-8 çıxış (ə, ı, ş itməsin)
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(
                "internal static class __SezrynUtf8 { [System.Runtime.CompilerServices.ModuleInitializer] internal static void Init() { " +
                "System.Console.OutputEncoding = new System.Text.UTF8Encoding(false); } }"));
        var dir = Path.Combine(Path.GetTempPath(), "Sezryn", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var dll = Path.Combine(dir, "program.dll");
        var emit = compilation.Emit(dll, cancellationToken: ct);
        var first = cells[0].Output;
        if (!emit.Success)
        {
            foreach (var d in emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10))
                cells[^1].Output.Write(OutputKind.Error, $"Sətir {d.Location.GetLineSpan().StartLinePosition.Line + 1}: {Messages.CSharp(d.Id, d.GetMessage(System.Globalization.CultureInfo.InvariantCulture))}\n");
            return;
        }
        File.WriteAllText(Path.ChangeExtension(dll, ".runtimeconfig.json"),
            "{\"runtimeOptions\":{\"tfm\":\"net8.0\",\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"8.0.0\"}}}");

        var info = new ProcessStartInfo(ScriptAnalyzer.Find("dotnet.exe") ?? throw new InvalidOperationException("dotnet tapılmadı"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = _path != null ? Path.GetDirectoryName(_path)! : dir,
        };
        info.ArgumentList.Add(dll);
        info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        // UTF-8 çıxış
        info.Environment["DOTNET_SYSTEM_CONSOLE_ALLOW_ANSI_COLOR_REDIRECTION"] = "0";
        _process = Process.Start(info)!;
        _process.StandardInput.Close();   // Console.ReadLine null qaytarır: interaktiv proqram üçün Ctrl+F5

        var current = first;
        var byNumber = cells.ToDictionary(c => c.Number, c => c.Output);
        var stderr = Task.Run(async () =>
        {
            string? line;
            while ((line = await _process.StandardError.ReadLineAsync()) != null) current.Write(OutputKind.Error, line + "\n");
        });
        string? text;
        using (ct.Register(Stop))
        {
            while ((text = await _process.StandardOutput.ReadLineAsync()) != null)
            {
                if (text.StartsWith(Marker) && int.TryParse(text[Marker.Length..], out var n) && byNumber.TryGetValue(n, out var target)) { current = target; continue; }
                current.Write(OutputKind.Out, text + "\n");
            }
        }
        await stderr;
        await _process.WaitForExitAsync(CancellationToken.None);
        if (ct.IsCancellationRequested) current.Write(OutputKind.Error, "Dayandırıldı.\n");
        else if (_process.ExitCode == unchecked((int)0xE0434352)) current.Write(OutputKind.Error, "Proqram tutulmayan istisna ilə dayandı\n");
        else if (_process.ExitCode != 0) current.Write(OutputKind.Info, $"Proqram {_process.ExitCode} kodu ilə bitdi\n");
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public void Stop()
    {
        try { if (_process is { HasExited: false }) _process.Kill(true); } catch (InvalidOperationException) { }
    }

    public void Restart() => Stop();
    public void Dispose() => Stop();
}

/// <summary>SQL: sənədin server sessiyası; müvəqqəti cədvəl və tranzaksiya icralar arasında qalır.</summary>
sealed class SqlKernel : IKernel
{
    readonly Func<SqlSession?> _session;
    public bool Stateful => true;
    public SqlBatchResult? Last { get; private set; }

    public SqlKernel(Func<SqlSession?> session) => _session = session;

    public async Task Run(IReadOnlyList<CellRun> cells, CancellationToken ct)
    {
        foreach (var cell in cells)
        {
            if (_session() is not { } session) { cell.Output.Write(OutputKind.Error, "Serverə qoşulmayıb: 🔌 düyməsini basın.\n"); return; }
            var result = await session.Run(cell.Code, 1, ct);
            Last = result;
            Show(result, cell.Output);
            if (result.Cancelled) return;
        }
    }

    public static void Show(SqlBatchResult result, IOutput output)
    {
        // nəticələr və mesajlar icra ardıcıllığında deyil: əvvəl cədvəllər, sonra mesajlar
        foreach (var table in result.Tables) output.Table(table, table.ExtendedProperties["truncated"] is true);
        foreach (var (text, error) in result.Messages) output.Write(error ? OutputKind.Error : OutputKind.Info, text + "\n");
        if (result.OpenTransaction) output.Write(OutputKind.Err, "Açıq tranzaksiya qalıb: COMMIT və ya ROLLBACK edin.\n");
        if (result.Cancelled) output.Write(OutputKind.Err, "İcra dayandırıldı.\n");
        output.Write(OutputKind.Info, $"{result.Elapsed.TotalMilliseconds:0} ms\n");
    }

    public void Stop() => _session()?.Cancel();
    public void Restart() { }
    public void Dispose() { }
}

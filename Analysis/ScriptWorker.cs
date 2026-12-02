using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sezryn.Analysis;

/// <summary>
/// Python/Node analiz serveri (Workers/server.py, server.js): bir dəfə açılır, sonra hər sorğu bir JSON sətridir.
/// Hər dil və əməliyyat üçün ayrı proses var ki, tamamlama analizin arxasında gözləməsin.
/// İstifadəçi kodu bu proseslərdə icra olunmur.
/// </summary>
sealed class ScriptWorker
{
    static readonly Dictionary<(Lang, string), ScriptWorker> Workers = new();
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    readonly Lang _lang;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly Queue<string> _errors = new();
    Process? _process;

    ScriptWorker(Lang lang) => _lang = lang;

    public static ScriptWorker For(Lang lang, string op)
    {
        lock (Workers)
        {
            if (!Workers.TryGetValue((lang, op), out var worker)) Workers[(lang, op)] = worker = new ScriptWorker(lang);
            return worker;
        }
    }

    /// <summary>Proqram bağlananda və ya testlərdə: bütün serverləri dayandırır.</summary>
    public static void StopAll()
    {
        lock (Workers)
        {
            foreach (var w in Workers.Values) w.Stop();
            Workers.Clear();
        }
    }

    /// <exception cref="TimeoutException">Server 5 saniyəyə cavab vermədi (proses dayandırılır).</exception>
    /// <exception cref="InvalidDataException">Server xəta qaytardı və ya çökdü.</exception>
    public async Task<JsonElement> Request(string op, object request, CancellationToken ct)
    {
        var node = JsonSerializer.SerializeToNode(request) as JsonObject ?? new JsonObject();
        node["op"] = op;
        var line = node.ToJsonString();

        await _gate.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            var process = Start();
            string? reply;
            using (var timeout = new CancellationTokenSource(Limit))
            {
                try
                {
                    // ct burada nəzərə alınmır: yarımçıq qalan cavab növbəti sorğunun cavabı kimi oxunmasın
                    await process.StandardInput.WriteLineAsync(line.AsMemory(), timeout.Token);
                    await process.StandardInput.FlushAsync(timeout.Token);
                    reply = await process.StandardOutput.ReadLineAsync(timeout.Token);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    Stop();
                    throw new TimeoutException();
                }
                catch (IOException)
                {
                    reply = null;   // proses çöküb, pipe bağlanıb
                }
            }
            if (reply == null)
            {
                var why = LastError();
                Stop();
                throw new InvalidDataException(why);
            }
            ct.ThrowIfCancellationRequested();

            using var doc = JsonDocument.Parse(reply);
            if (doc.RootElement.TryGetProperty("error", out var error)) throw new InvalidDataException(error.GetString() ?? "naməlum xəta");
            return doc.RootElement.GetProperty("ok").Clone();
        }
        finally { _gate.Release(); }
    }

    Process Start()
    {
        if (_process is { HasExited: false } alive) return alive;
        _process?.Dispose();
        lock (_errors) _errors.Clear();

        var py = _lang == Lang.Python;
        var exe = ScriptAnalyzer.Find(py ? "python.exe" : "node.exe") ?? throw new InvalidDataException(py ? "Python tapılmadı" : "Node.js tapılmadı");
        var folder = Path.Combine(AppContext.BaseDirectory, "Workers");
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in py ? new[] { "-I", "-X", "utf8" } : new[] { "--experimental-vm-modules", "--no-warnings" }) info.ArgumentList.Add(arg);
        info.ArgumentList.Add(Path.Combine(folder, py ? "server.py" : "server.js"));

        var process = Process.Start(info) ?? throw new InvalidDataException("Server başladılmadı");
        process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            lock (_errors)
            {
                _errors.Enqueue(e.Data);
                while (_errors.Count > 20) _errors.Dequeue();
            }
        };
        process.BeginErrorReadLine();
        return _process = process;
    }

    string LastError()
    {
        lock (_errors) return _errors.LastOrDefault()?.Trim() ?? "Analiz serveri gözlənilmədən dayandı";
    }

    void Stop()
    {
        var process = _process;
        _process = null;
        if (process == null) return;
        try { if (!process.HasExited) process.Kill(true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process.Dispose();
    }
}

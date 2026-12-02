using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace Sezryn.Analysis.Sql;

public enum SqlAuth { Windows, SqlServer }

/// <summary>Bağlantı parametrləri. Parol faylda yalnız Windows DPAPI ilə şifrələnmiş saxlanır.</summary>
public sealed class SqlProfile
{
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public SqlAuth Auth { get; set; } = SqlAuth.Windows;
    public string User { get; set; } = "";
    public bool Encrypt { get; set; } = true;
    public bool TrustCertificate { get; set; }
    public int Timeout { get; set; } = 15;
    /// <summary>DPAPI (CurrentUser) ilə şifrələnmiş, base64.</summary>
    public string? SavedPassword { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public string Password { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore] public bool IsLocalDb => Server.TrimStart().StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase);

    public string Title => $"{Server}{(Database.Length > 0 ? " / " + Database : "")}";

    /// <param name="purpose">Ayrı ad ayrı pul (pool) deməkdir: yoxlama bağlantısı heç vaxt icrada işlənmir.</param>
    public string ConnectionString(string purpose, string? database = null)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = Server,
            InitialCatalog = database ?? Database,
            Encrypt = Encrypt ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional,
            TrustServerCertificate = TrustCertificate,
            // LocalDB ilk dəfə açılanda serveri işə salır, bir neçə saniyə çəkir
            ConnectTimeout = Math.Clamp(IsLocalDb ? Math.Max(Timeout, 45) : Timeout, 3, 120),
            ApplicationName = "Sezryn " + purpose,
            MultipleActiveResultSets = false,
        };
        if (Auth == SqlAuth.Windows) builder.IntegratedSecurity = true;
        else
        {
            builder.UserID = User;
            builder.Password = Password;
        }
        return builder.ConnectionString;
    }

    public SqlProfile Copy() => (SqlProfile)MemberwiseClone();
}

public static class SqlProfiles
{
    static string File => Path.Combine(Brand.Roaming, "connections.json");

    public static List<SqlProfile> Load()
    {
        try
        {
            return System.IO.File.Exists(File) ? JsonSerializer.Deserialize<List<SqlProfile>>(System.IO.File.ReadAllText(File)) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public static void Save(SqlProfile profile, bool rememberPassword)
    {
        var all = Load();
        all.RemoveAll(p => Same(p, profile));
        var stored = profile.Copy();
        stored.SavedPassword = rememberPassword && profile.Auth == SqlAuth.SqlServer && profile.Password.Length > 0
            ? Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(profile.Password), null, DataProtectionScope.CurrentUser))
            : null;
        all.Insert(0, stored);
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, JsonSerializer.Serialize(all.Take(20), new JsonSerializerOptions { WriteIndented = true }));
    }

    public static string Unprotect(SqlProfile profile)
    {
        if (profile.SavedPassword == null) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(profile.SavedPassword), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return ""; }
    }

    static bool Same(SqlProfile a, SqlProfile b) =>
        a.Server.Equals(b.Server, StringComparison.OrdinalIgnoreCase) && a.Auth == b.Auth && a.User.Equals(b.User, StringComparison.OrdinalIgnoreCase);
}

public record SqlColumn(string Name, string Type, bool Nullable);
public record SqlObject(string Schema, string Name, string Type, List<SqlColumn> Columns)
{
    public bool IsTable => Type is "U" or "V" or "IF" or "TF";
    public string Kind => Type switch { "U" => "cədvəl", "V" => "view", "P" => "prosedur", "IF" or "TF" => "cədvəl funksiyası", "FN" => "funksiya", _ => "obyekt" };
}

public sealed class SqlSchema
{
    public List<SqlObject> Objects { get; init; } = new();
    public List<string> Schemas { get; init; } = new();

    public IEnumerable<SqlObject> Find(string name, string? schema) => Objects.Where(o =>
        o.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && (schema == null || o.Schema.Equals(schema, StringComparison.OrdinalIgnoreCase)));
}

public record SqlServerError(int Number, int Line, int Class, string Message);

public sealed class SqlBatchResult
{
    public List<DataTable> Tables { get; } = new();
    public List<(string Text, bool Error)> Messages { get; } = new();
    public TimeSpan Elapsed { get; set; }
    public bool Cancelled { get; set; }
    public bool OpenTransaction { get; set; }
}

/// <summary>Bir sənədin serverlə əlaqəsi: sxem, canlı yoxlama və icra.</summary>
public sealed class SqlSession : IDisposable
{
    public const int RowLimit = 10000;

    public SqlProfile Profile { get; }
    public SqlSchema? Schema { get; private set; }
    public List<string> Databases { get; private set; } = new();
    public string? SchemaError { get; private set; }

    SqlConnection? _run;
    SqlCommand? _running;
    DateTime _lastValidation;

    public SqlSession(SqlProfile profile) => Profile = profile;

    /// <summary>LocalDB quraşdırılıbsa standart instansiya adı.</summary>
    public static string? LocalDb()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft SQL Server");
        if (!Directory.Exists(root)) return null;
        var tool = Directory.EnumerateDirectories(root).Select(d => Path.Combine(d, "Tools", "Binn", "SqlLocalDB.exe")).FirstOrDefault(File.Exists);
        return tool == null ? null : @"(localdb)\MSSQLLocalDB";
    }

    public static async Task<List<string>> Test(SqlProfile profile, CancellationToken ct)
    {
        await using var connection = new SqlConnection(profile.ConnectionString("bağlantı", "master"));
        await connection.OpenAsync(ct);
        await using var command = new SqlCommand("SELECT name FROM sys.databases WHERE state = 0 AND HAS_DBACCESS(name) = 1 ORDER BY name", connection);
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) names.Add(reader.GetString(0));
        return names;
    }

    public async Task Connect(CancellationToken ct)
    {
        Databases = await Test(Profile, ct);
        if (Profile.Database.Length == 0)
        {
            await using var probe = new SqlConnection(Profile.ConnectionString("bağlantı"));
            await probe.OpenAsync(ct);
            Profile.Database = probe.Database;
        }
        await LoadSchema(ct);
    }

    public async Task ChangeDatabase(string database, CancellationToken ct)
    {
        Profile.Database = database;
        _run?.Dispose();
        _run = null;
        await LoadSchema(ct);
    }

    public async Task LoadSchema(CancellationToken ct)
    {
        const string query = """
            SELECT s.name, o.name, RTRIM(o.type), c.name, TYPE_NAME(c.user_type_id), c.max_length, c.is_nullable
            FROM sys.objects o
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            LEFT JOIN sys.columns c ON c.object_id = o.object_id
            WHERE o.type IN ('U','V','P','FN','IF','TF') AND o.is_ms_shipped = 0
            ORDER BY s.name, o.name, c.column_id;
            SELECT name FROM sys.schemas WHERE principal_id < 16384 OR name = 'dbo' ORDER BY name;
            """;
        try
        {
            await using var connection = new SqlConnection(Profile.ConnectionString("sxem"));
            await connection.OpenAsync(ct);
            await using var command = new SqlCommand(query, connection) { CommandTimeout = 60 };
            await using var reader = await command.ExecuteReaderAsync(ct);
            var objects = new Dictionary<(string, string), SqlObject>();
            while (await reader.ReadAsync(ct))
            {
                var key = (reader.GetString(0), reader.GetString(1));
                if (!objects.TryGetValue(key, out var item)) objects[key] = item = new(key.Item1, key.Item2, reader.GetString(2), new());
                if (!reader.IsDBNull(3))
                {
                    var type = reader.IsDBNull(4) ? "" : reader.GetString(4);
                    var length = reader.GetInt16(5);
                    if (type is "varchar" or "nvarchar" or "char" or "nchar" or "varbinary")
                        type += length == -1 ? "(max)" : $"({(type.StartsWith('n') ? length / 2 : length)})";
                    item.Columns.Add(new(reader.GetString(3), type, reader.GetBoolean(6)));
                }
            }
            await reader.NextResultAsync(ct);
            var schemas = new List<string>();
            while (await reader.ReadAsync(ct)) schemas.Add(reader.GetString(0));
            Schema = new SqlSchema { Objects = objects.Values.ToList(), Schemas = schemas };
            SchemaError = null;
        }
        catch (SqlException e)
        {
            SchemaError = e.Message;
        }
    }

    /// <summary>
    /// Server sorğunu SET NOEXEC ON ilə yalnız kompilyasiya edir, icra etmir.
    /// NOEXEC-i söndürə bilən mətn heç vaxt göndərilmir; yoxlama ayrı bağlantı hovuzundadır.
    /// </summary>
    public async Task<List<SqlServerError>?> Validate(string text, CancellationToken ct)
    {
        if (text.Length > 200_000 || !SafeToCompile(text)) return null;
        // serveri hər hərfdə yormayaq
        var wait = _lastValidation.AddMilliseconds(1200) - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
        _lastValidation = DateTime.UtcNow;

        var errors = new List<SqlServerError>();
        await using var connection = new SqlConnection(Profile.ConnectionString("yoxlama"));
        await connection.OpenAsync(ct);
        await using (var off = new SqlCommand("SET NOEXEC ON;", connection)) await off.ExecuteNonQueryAsync(ct);

        foreach (var batch in Batches(text))
        {
            ct.ThrowIfCancellationRequested();
            await using var command = new SqlCommand(batch.Text, connection) { CommandTimeout = 10 };
            try { await command.ExecuteNonQueryAsync(ct); }
            catch (SqlException e)
            {
                foreach (SqlError error in e.Errors)
                    if (error.Class > 10) errors.Add(new(error.Number, batch.Line + Math.Max(1, error.LineNumber) - 1, error.Class, error.Message));
            }
        }
        return errors;
    }

    /// <summary>Şərh və sətirlərdən kənarda NOEXEC, PARSEONLY və FMTONLY yoxdursa.</summary>
    public static bool SafeToCompile(string text)
    {
        foreach (var t in Lexer.Scan(text, Lang.Sql))
        {
            if (t.Kind is Kind.Comment or Kind.String) continue;
            var word = text.Substring(t.Start, t.Length).Trim('[', ']', '"');
            if (word.Equals("NOEXEC", StringComparison.OrdinalIgnoreCase) || word.Equals("PARSEONLY", StringComparison.OrdinalIgnoreCase)
                || word.Equals("FMTONLY", StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    public record Batch(string Text, int Line, int Repeat);

    /// <summary>GO yalnız öz sətrində, şərh və sətir daxilində deyilsə ayırıcıdır.</summary>
    public static List<Batch> Batches(string text)
    {
        var literal = Lexer.Scan(text, Lang.Sql).Where(t => t.Kind is Kind.Comment or Kind.String).ToList();
        bool Inside(int at) => literal.Any(t => t.Start < at && at < t.Start + t.Length);

        var result = new List<Batch>();
        var lines = text.Split('\n');
        int start = 0, offset = 0, firstLine = 1;
        for (var i = 0; i < lines.Length; i++)
        {
            var match = Regex.Match(lines[i], @"^\s*GO(?:\s+(\d+))?\s*(?:--.*)?\r?$", RegexOptions.IgnoreCase);
            if (match.Success && !Inside(offset))
            {
                var body = text[start..offset];
                if (body.Trim().Length > 0) result.Add(new(body, firstLine, match.Groups[1].Success ? Math.Clamp(int.Parse(match.Groups[1].Value), 1, 1000) : 1));
                start = offset + lines[i].Length + 1;
                firstLine = i + 2;
            }
            offset += lines[i].Length + 1;
        }
        if (start < text.Length && text[start..].Trim().Length > 0) result.Add(new(text[start..], firstLine, 1));
        return result;
    }

    /// <summary>Eyni sessiyada icra: müvəqqəti cədvəllər və tranzaksiya növbəti icraya qalır.</summary>
    public async Task<SqlBatchResult> Run(string text, int firstLine, CancellationToken ct)
    {
        var result = new SqlBatchResult();
        var clock = Stopwatch.StartNew();
        if (_run is not { State: ConnectionState.Open })
        {
            _run?.Dispose();
            _run = new SqlConnection(Profile.ConnectionString("icra"));
            await _run.OpenAsync(ct);
        }
        var connection = _run;
        void Info(object? _, SqlInfoMessageEventArgs e)
        {
            foreach (SqlError error in e.Errors) result.Messages.Add((error.Message, false));
        }
        connection.InfoMessage += Info;
        try
        {
            foreach (var batch in Batches(text))
            {
                for (var repeat = 0; repeat < batch.Repeat; repeat++)
                {
                    if (ct.IsCancellationRequested) { result.Cancelled = true; break; }
                    await using var command = new SqlCommand(batch.Text, connection) { CommandTimeout = 0 };
                    command.StatementCompleted += (_, e) => result.Messages.Add(($"({e.RecordCount} sətir)", false));
                    _running = command;
                    try
                    {
                        await using var reader = await command.ExecuteReaderAsync(ct);
                        do
                        {
                            if (reader.FieldCount == 0) continue;
                            var table = new DataTable();
                            for (var i = 0; i < reader.FieldCount; i++)
                            {
                                var name = reader.GetName(i);
                                table.Columns.Add(name.Length == 0 ? $"(adsız {i + 1})" : Unique(table, name), typeof(object));
                            }
                            var values = new object[reader.FieldCount];
                            while (await reader.ReadAsync(ct))
                            {
                                if (table.Rows.Count >= RowLimit)
                                {
                                    table.ExtendedProperties["truncated"] = true;
                                    break;
                                }
                                reader.GetValues(values);
                                table.Rows.Add(values);
                            }
                            result.Tables.Add(table);
                        } while (await reader.NextResultAsync(ct));
                    }
                    catch (SqlException) when (ct.IsCancellationRequested)
                    {
                        result.Cancelled = true;
                        break;
                    }
                    catch (SqlException e)
                    {
                        foreach (SqlError error in e.Errors)
                            result.Messages.Add(($"Sətir {batch.Line + Math.Max(1, error.LineNumber) - 1 + firstLine - 1}: {error.Message} (Msg {error.Number})", error.Class > 10));
                    }
                    catch (OperationCanceledException)
                    {
                        result.Cancelled = true;
                        break;
                    }
                    finally { _running = null; }
                }
                if (result.Cancelled) break;
            }
            if (connection.State == ConnectionState.Open)
            {
                await using var count = new SqlCommand("SELECT @@TRANCOUNT", connection);
                result.OpenTransaction = Convert.ToInt32(await count.ExecuteScalarAsync(CancellationToken.None)) > 0;
            }
        }
        finally
        {
            connection.InfoMessage -= Info;
            result.Elapsed = clock.Elapsed;
        }
        return result;
    }

    static string Unique(DataTable table, string name)
    {
        var candidate = name;
        for (var i = 2; table.Columns.Contains(candidate); i++) candidate = $"{name} ({i})";
        return candidate;
    }

    public void Cancel() => _running?.Cancel();

    public void Dispose()
    {
        _run?.Dispose();
        _run = null;
    }
}

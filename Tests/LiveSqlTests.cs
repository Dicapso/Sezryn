using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Sezryn.Analysis;
using Sezryn.Analysis.Completion;
using Sezryn.Analysis.Sql;

/// <summary>Real SQL Server (LocalDB sınaq instansiyası) üzərində. Yalnız SezrynDemo bazasına toxunur.</summary>
static class LiveSqlTests
{
    static int _failed, _passed;

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "OK   " : "FAIL ") + name.Replace("\r", "").Replace("\n", "⏎"));
        if (ok) _passed++; else _failed++;
    }

    static async Task<int> Count(SqlProfile p, string table)
    {
        await using var c = new SqlConnection(p.ConnectionString("test", "SezrynDemo"));
        await c.OpenAsync();
        await using var cmd = new SqlCommand($"SELECT COUNT(*) FROM {table}", c);
        return (int)(await cmd.ExecuteScalarAsync())!;
    }

    public static async Task<int> Run(string server)
    {
        // 1. Şifrələmə: öz-imzalı sertifikat etibarsız sayılmalıdır, açıq icazə ilə qoşulmalıdır
        var strict = new SqlProfile { Server = server, Auth = SqlAuth.Windows, Encrypt = true, TrustCertificate = false, Timeout = 20 };
        string? strictError = null;
        try { await SqlSession.Test(strict, default); }
        catch (SqlException e) { strictError = e.Message; }
        Console.WriteLine("     ciddi rejim: " + (strictError ?? "qoşuldu").Split('\n')[0]);

        var profile = new SqlProfile { Server = server, Auth = SqlAuth.Windows, Encrypt = true, TrustCertificate = true, Timeout = 20, Database = "master" };
        var databases = await SqlSession.Test(profile, default);
        Check(databases.Contains("master"), $"qoşuldu, {databases.Count} baza");

        var admin = new SqlSession(profile);
        await admin.Connect(default);
        var setup = await admin.Run("""
            IF DB_ID('SezrynDemo') IS NOT NULL
            BEGIN
                ALTER DATABASE SezrynDemo SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE SezrynDemo;
            END
            GO
            CREATE DATABASE SezrynDemo;
            GO
            USE SezrynDemo;
            CREATE TABLE dbo.Users (Id INT IDENTITY PRIMARY KEY, Ad NVARCHAR(50) NOT NULL, Email NVARCHAR(100) NULL, Silinib DATETIME NULL);
            CREATE TABLE dbo.Orders (Id INT IDENTITY PRIMARY KEY, UserId INT NOT NULL REFERENCES dbo.Users(Id), Mebleg DECIMAL(10,2) NOT NULL, Tarix DATETIME2 NOT NULL DEFAULT SYSDATETIME());
            INSERT dbo.Users (Ad, Email) VALUES (N'Elvin Həsənov', 'elvin@example.com'), (N'Rauf Quliyev', NULL), (N'Kamran Əliyev', 'kamran@example.com');
            INSERT dbo.Orders (UserId, Mebleg) VALUES (1, 12.50), (1, 7.00), (3, 99.99);
            GO
            CREATE VIEW dbo.Hesabat AS SELECT u.Ad, SUM(o.Mebleg) AS Cem FROM dbo.Users u JOIN dbo.Orders o ON o.UserId = u.Id GROUP BY u.Ad;
            """, 1, default);
        Check(setup.Messages.All(m => !m.Error), "sınaq bazası yaradıldı: " + string.Join(" | ", setup.Messages.Where(m => m.Error).Select(m => m.Text)));
        admin.Dispose();

        var demo = profile.Copy();
        demo.Database = "SezrynDemo";
        var session = new SqlSession(demo);
        await session.Connect(default);
        Check(session.Schema?.Objects.Any(o => o.Name == "Users" && o.Columns.Count == 4) == true && session.Schema.Objects.Any(o => o.Name == "Hesabat" && o.Type == "V"),
            $"sxem oxundu: {string.Join(", ", session.Schema?.Objects.Select(o => $"{o.Name}({o.Columns.Count})") ?? Array.Empty<string>())}");

        // 2. Canlı yoxlama: icra etmədən
        async Task<List<Problem>> Live(string sql) => (await Engine.AnalyzeFile(sql, Lang.Sql, null, default, session)).Problems;
        string Fixed(string sql, List<Problem> found) => TextEdits.Apply(sql, TextEdits.SafeEdits(found));

        var watch = Stopwatch.StartNew();
        var p1 = await Live("SELECT * FROM Usres");
        Check(Fixed("SELECT * FROM Usres", p1) == "SELECT * FROM Users", $"cədvəl adı səhvi düzəldi ({watch.ElapsedMilliseconds} ms)");
        var p2 = await Live("SELECT Id, Emial FROM dbo.Users");
        Check(p2.Any(p => p.Message.Contains("207") && p.Fixes.Any(f => f.Edits[0].Text == "Email")), "server sütun xətasını tapdı və Email təklif etdi: " + string.Join(" | ", p2.Select(p => p.Message)));
        var p3 = await Live("SELECT u.Emial FROM Users u");
        Check(Fixed("SELECT u.Emial FROM Users u", p3) == "SELECT u.Email FROM Users u", "ləqəbin sütunu düzəldi");
        var p4 = await Live("SELECT Id FROM Users WHERE Id = 'abc' +");
        Check(p4.Any(p => p.Message.StartsWith("Server:")), "server sintaksis xətası göstərildi: " + string.Join(" | ", p4.Select(p => p.Message)));
        var p5 = await Live("SELECT u.Ad, SUM(o.Mebleg) FROM Users u JOIN Orders o ON o.UserId = u.Id GROUP BY u.Ad");
        Check(p5.Count == 0, "düzgün sorğuda xəta yoxdur: " + string.Join(" | ", p5.Select(p => p.Message)));
        var p6 = await Live("SELECT Ad, COUNT(*) FROM Users");
        Check(p6.Any(p => p.Message.Contains("8120")), "server qruplaşdırma xətasını tapdı: " + string.Join(" | ", p6.Select(p => p.Message)));

        var before = await Count(demo, "dbo.Users");
        await Live("DELETE FROM dbo.Users; DROP TABLE dbo.Orders;");
        await Live("SET NOEXEC OFF; DELETE FROM dbo.Users;");
        await Live("CREATE TABLE dbo.Yeni (Id INT); INSERT dbo.Users (Ad) VALUES ('x');");
        await Live("EXEC('DELETE FROM dbo.Users')");
        var after = await Count(demo, "dbo.Users");
        var orders = await Count(demo, "dbo.Orders");
        await using (var check = new SqlConnection(demo.ConnectionString("test")))
        {
            await check.OpenAsync();
            await using var cmd = new SqlCommand("SELECT COUNT(*) FROM sys.tables WHERE name = 'Yeni'", check);
            Check(before == 3 && after == 3 && orders == 3 && (int)(await cmd.ExecuteScalarAsync())! == 0, $"canlı yoxlama heç nə icra etmədi (sətir {before}→{after}, sifariş {orders})");
        }

        // 3. Tamamlama real sxemlə
        async Task<List<string>> Labels(string source)
        {
            var caret = source.IndexOf('|');
            var text = source.Remove(caret, 1);
            var list = await Completer.Complete(text, Lang.Sql, null, caret, false, default, session);
            return list == null ? new() : Completer.Filter(list.Items, text[list.Start..caret]).Select(i => i.Label).ToList();
        }
        Check((await Labels("SELECT u.| FROM Users u")).Contains("Email"), "tamamlama: ləqəbin sütunları");
        Check((await Labels("SELECT * FROM Hes|")).FirstOrDefault() == "Hesabat", "tamamlama: view adı");
        Check((await Labels("SELECT Meb| FROM Orders")).Contains("Mebleg"), "tamamlama: istifadə olunan cədvəlin sütunu");

        // 4. İcra
        var r1 = await session.Run("SELECT * FROM dbo.Users ORDER BY Id;\r\nPRINT N'Salam, Elvin';\r\nSELECT * FROM dbo.Hesabat;", 1, default);
        Check(r1.Tables.Count == 2 && r1.Tables[0].Rows.Count == 3 && r1.Tables[0].Rows[1]["Email"] is DBNull, $"iki nəticə dəsti, NULL dəyər ({r1.Tables.Count} dəst)");
        Check(r1.Messages.Any(m => m.Text == "Salam, Elvin") && r1.Messages.Any(m => m.Text == "(3 sətir)"), "PRINT və sətir sayı mesajları: " + string.Join(" | ", r1.Messages.Select(m => m.Text)));

        var r2 = await session.Run("SELECT 1;\r\nGO\r\nSELECT * FROM YoxCedvel;\r\nGO\r\nSELECT 2;", 10, default);
        var error = r2.Messages.FirstOrDefault(m => m.Error).Text ?? "";
        Check(r2.Tables.Count == 2 && error.StartsWith("Sətir 12:") && error.Contains("208"), $"xəta sətri düzgün, növbəti batch davam etdi: {error}");

        var r3 = await session.Run("PRINT 'x';\r\nGO 3", 1, default);
        Check(r3.Messages.Count(m => m.Text == "x") == 3, "GO 3 üç dəfə icra etdi");

        await session.Run("CREATE TABLE #sinaq (Id INT); INSERT #sinaq VALUES (7);", 1, default);
        var r4 = await session.Run("SELECT Id FROM #sinaq;", 1, default);
        Check(r4.Tables.Count == 1 && (int)r4.Tables[0].Rows[0][0] == 7, "müvəqqəti cədvəl sonrakı icrada qalır (eyni sessiya)");

        var r5 = await session.Run("BEGIN TRANSACTION; UPDATE dbo.Users SET Ad = Ad WHERE Id = 1;", 1, default);
        Check(r5.OpenTransaction, "açıq tranzaksiya aşkarlandı");
        var r6 = await session.Run("ROLLBACK;", 1, default);
        Check(!r6.OpenTransaction, "ROLLBACK-dan sonra tranzaksiya yoxdur");

        var big = await session.Run("SELECT TOP 12000 a.object_id FROM sys.all_objects a CROSS JOIN sys.all_objects b;", 1, default);
        Check(big.Tables[0].Rows.Count == SqlSession.RowLimit && big.Tables[0].ExtendedProperties["truncated"] is true, $"sətir limiti: {big.Tables[0].Rows.Count}");

        watch.Restart();
        using var cancel = new CancellationTokenSource();
        var slow = session.Run("WAITFOR DELAY '00:00:15'; SELECT 1;", 1, cancel.Token);
        await Task.Delay(700);
        session.Cancel();
        cancel.Cancel();
        var r7 = await slow;
        Check(watch.ElapsedMilliseconds < 5000 && r7.Cancelled && r7.Messages.All(m => !m.Error), $"dayandırma işlədi ({watch.ElapsedMilliseconds} ms, cancelled={r7.Cancelled}, mesaj={string.Join(" | ", r7.Messages.Select(m => m.Text))})");
        var r8 = await session.Run("SELECT 1 AS ok;", 1, default);
        Check(r8.Tables.Count == 1, "dayandırmadan sonra sessiya işləyir");

        // 5. Baza dəyişmək
        await session.ChangeDatabase("master", default);
        Check(session.Schema != null && session.Schema.Objects.All(o => o.Name != "Users"), "baza dəyişəndə sxem yeniləndi");
        session.Dispose();

        Console.WriteLine($"CANLI SQL KEÇDİ {_passed} / {_passed + _failed}");
        return _failed;
    }
}

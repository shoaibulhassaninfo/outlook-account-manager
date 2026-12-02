using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

// Local SQLite store. Passwords are NEVER stored here - only in
// Windows Credential Manager (see CredentialService).
public sealed class DatabaseService
{
    private readonly string _path;
    public string DbPath => _path;

    // If the database cannot be opened at all (locked folder, bad path,
    // corrupt file), the app must still open and say so — never die in the
    // constructor with a generic TargetInvocationException.
    public string? InitError { get; private set; }
    public bool IsAvailable => InitError == null;

    public DatabaseService()
    {
        // Primary location first; temp folder as a fallback so a strange
        // profile path (spaces, trailing space, redirected folders) does not
        // kill the app on first run.
        string? lastError = null;
        string? chosenDir = null;
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OutlookAccountManager"),
            Path.Combine(Path.GetTempPath(), "OutlookAccountManager")
        };
        foreach (var dir in candidates)
        {
            try { Directory.CreateDirectory(dir); chosenDir = dir; break; }
            catch (Exception ex) { lastError = ex.Message; }
        }
        if (chosenDir == null)
        {
            _path = Path.Combine(candidates[0], "accounts.db");
            InitError = "Database folder nahi ban saka: " + lastError;
            return;
        }
        _path = Path.Combine(chosenDir, "accounts.db");
        try { Initialize(); }
        catch (Exception ex) { InitError = "Database init fail hua (" + _path + "): " + ex.Message; }
    }

    private SqliteConnection Connect()
    {
        try
        {
            var c = new SqliteConnection($"Data Source={_path}");
            c.Open();
            return c;
        }
        catch (Exception ex)
        {
            // Readable error with the real path — this is what lands in
            // crash.log when the DB is the thing that failed.
            throw new InvalidOperationException("Database open nahi ho saki (" + _path + "): " + ex.Message, ex);
        }
    }

    private void Initialize()
    {
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Accounts (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ClientName TEXT NOT NULL, AccountName TEXT NOT NULL,
                Email TEXT NOT NULL UNIQUE, BrowserProfile TEXT NOT NULL DEFAULT 'Default',
                Browser TEXT NOT NULL DEFAULT 'BuiltIn', Notes TEXT NOT NULL DEFAULT '',
                RecoveryEmail TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL,
                LastAccessed TEXT NULL, Status INTEGER NOT NULL DEFAULT 1,
                AssignedEmulator TEXT NULL, HasStoredPassword INTEGER NOT NULL DEFAULT 0,
                EffectiveProfileDir TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS Logs (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Time TEXT NOT NULL, Category TEXT NOT NULL, Message TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS EmulatorAssignments (
                InstanceId TEXT PRIMARY KEY, AccountEmail TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
        // v0.04 migration: per-account IP mode override. Defensive — on a
        // database that already has the column this throws "duplicate column
        // name", which is the success case, so it is swallowed.
        try
        {
            using var mig = c.CreateCommand();
            mig.CommandText = "ALTER TABLE Accounts ADD COLUMN IpMode TEXT NOT NULL DEFAULT '';";
            mig.ExecuteNonQuery();
        }
        catch { }
        // v0.16 (Task 2) migration: stored log level. Same defensive
        // pattern — old databases gain Level TEXT DEFAULT 'Info', so
        // every pre-0.16 row reads back as Info (never a green Success
        // by substring accident).
        try
        {
            using var mig = c.CreateCommand();
            mig.CommandText = "ALTER TABLE Logs ADD COLUMN Level TEXT NOT NULL DEFAULT 'Info';";
            mig.ExecuteNonQuery();
        }
        catch { }
        // v0.16 (Task 5) migration: two-step-verification flag. FLAG
        // ONLY — the TOTP secret key and recovery code live in Windows
        // Credential Manager, never in this table (no 2FA key / recovery
        // code / TOTP code column may ever be added here).
        try
        {
            using var mig = c.CreateCommand();
            mig.CommandText = "ALTER TABLE Accounts ADD COLUMN HasTwoFactor INTEGER NOT NULL DEFAULT 0;";
            mig.ExecuteNonQuery();
        }
        catch { }
        // v0.41 (Item G) migration: the profile dir the account's
        // sign-in ACTUALLY lives in (fresh-retry / suffixed session
        // dir). Empty = the default per-account dir. Same defensive
        // pattern — old databases gain the column with '' (never a
        // wrong dir; the reopen falls back to the default dir).
        try
        {
            using var mig = c.CreateCommand();
            mig.CommandText = "ALTER TABLE Accounts ADD COLUMN EffectiveProfileDir TEXT NOT NULL DEFAULT '';";
            mig.ExecuteNonQuery();
        }
        catch { }
    }

    public List<Account> GetAccounts()
    {
        var list = new List<Account>();
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT Id,ClientName,AccountName,Email,BrowserProfile,Browser,Notes,RecoveryEmail,CreatedAt,LastAccessed,Status,AssignedEmulator,HasStoredPassword,IpMode,HasTwoFactor,EffectiveProfileDir FROM Accounts ORDER BY ClientName, AccountName";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Account
            {
                Id = r.GetInt32(0), ClientName = r.GetString(1), AccountName = r.GetString(2),
                Email = r.GetString(3), BrowserProfile = r.GetString(4), Browser = r.GetString(5),
                Notes = r.GetString(6), RecoveryEmail = r.GetString(7),
                CreatedAt = DateTime.Parse(r.GetString(8)),
                LastAccessed = r.IsDBNull(9) ? null : DateTime.Parse(r.GetString(9)),
                Status = (LoginStatus)r.GetInt32(10),
                AssignedEmulator = r.IsDBNull(11) ? null : r.GetString(11),
                HasStoredPassword = r.GetInt32(12) == 1,
                IpMode = r.IsDBNull(13) ? "" : r.GetString(13),
                HasTwoFactor = r.GetInt32(14) == 1,
                EffectiveProfileDir = r.IsDBNull(15) ? "" : r.GetString(15)
            });
        }
        return list;
    }

    // v0.14: duplicate guard for auto-save (single FillFinished +
    // external completed-creation poll). The Email column is UNIQUE, so
    // an unchecked insert would throw; callers check first so a second
    // save of the same completed signup (e.g. user pressed "Save Created"
    // after auto-save already ran) is a silent no-op, not an error.
    public bool EmailExists(string email)
    {
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM Accounts WHERE Email=$em COLLATE NOCASE LIMIT 1";
        cmd.Parameters.AddWithValue("$em", email);
        using var r = cmd.ExecuteReader();
        return r.Read();
    }

    public int AddAccount(Account a)
    {
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO Accounts (ClientName,AccountName,Email,BrowserProfile,Browser,Notes,RecoveryEmail,CreatedAt,Status,HasStoredPassword,IpMode,HasTwoFactor,EffectiveProfileDir) VALUES ($cn,$an,$em,$bp,$br,$nt,$re,$ca,$st,$hp,$ip,$tf,$epd); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$cn", a.ClientName); cmd.Parameters.AddWithValue("$an", a.AccountName);
        cmd.Parameters.AddWithValue("$em", a.Email); cmd.Parameters.AddWithValue("$bp", a.BrowserProfile);
        cmd.Parameters.AddWithValue("$br", a.Browser); cmd.Parameters.AddWithValue("$nt", a.Notes);
        cmd.Parameters.AddWithValue("$re", a.RecoveryEmail); cmd.Parameters.AddWithValue("$ca", a.CreatedAt.ToString("o"));
        cmd.Parameters.AddWithValue("$st", (int)a.Status); cmd.Parameters.AddWithValue("$hp", a.HasStoredPassword ? 1 : 0);
        cmd.Parameters.AddWithValue("$ip", a.IpMode ?? "");
        cmd.Parameters.AddWithValue("$tf", a.HasTwoFactor ? 1 : 0);
        cmd.Parameters.AddWithValue("$epd", a.EffectiveProfileDir ?? "");
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public void UpdateAccount(Account a)
    {
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE Accounts SET ClientName=$cn,AccountName=$an,Email=$em,BrowserProfile=$bp,Browser=$br,Notes=$nt,RecoveryEmail=$re,LastAccessed=$la,Status=$st,AssignedEmulator=$ae,HasStoredPassword=$hp,IpMode=$ip,HasTwoFactor=$tf,EffectiveProfileDir=$epd WHERE Id=$id";
        cmd.Parameters.AddWithValue("$cn", a.ClientName); cmd.Parameters.AddWithValue("$an", a.AccountName);
        cmd.Parameters.AddWithValue("$em", a.Email); cmd.Parameters.AddWithValue("$bp", a.BrowserProfile);
        cmd.Parameters.AddWithValue("$br", a.Browser); cmd.Parameters.AddWithValue("$nt", a.Notes);
        cmd.Parameters.AddWithValue("$re", a.RecoveryEmail);
        cmd.Parameters.AddWithValue("$la", a.LastAccessed.HasValue ? a.LastAccessed.Value.ToString("o") : DBNull.Value);
        cmd.Parameters.AddWithValue("$st", (int)a.Status);
        cmd.Parameters.AddWithValue("$ae", (object?)a.AssignedEmulator ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$hp", a.HasStoredPassword ? 1 : 0);
        cmd.Parameters.AddWithValue("$ip", a.IpMode ?? "");
        cmd.Parameters.AddWithValue("$tf", a.HasTwoFactor ? 1 : 0);
        cmd.Parameters.AddWithValue("$epd", a.EffectiveProfileDir ?? "");
        cmd.Parameters.AddWithValue("$id", a.Id);
        cmd.ExecuteNonQuery();
    }

    // v0.50 (Item 6): targeted access bookkeeping for OpenAccountAsync.
    // The open changes ONLY LastAccessed + EffectiveProfileDir — but the
    // old code called full UpdateAccount(a), which rewrites EVERY column
    // including Browser. Callers pass one-off COPIES (row ▾ menu "open in
    // a different browser", Multi-Window override, Built-in nav) whose
    // Browser is the OVERRIDE, not the saved preference — so every such
    // open silently overwrote the account's saved browser (the row menu
    // comment promises the opposite: "without changing the account's
    // saved browser"). This method writes only the two access fields.
    public void UpdateAccessInfo(int id, DateTime lastAccessed, string effectiveProfileDir)
    {
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE Accounts SET LastAccessed=$la,EffectiveProfileDir=$epd WHERE Id=$id";
        cmd.Parameters.AddWithValue("$la", lastAccessed.ToString("o"));
        cmd.Parameters.AddWithValue("$epd", effectiveProfileDir ?? "");
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void DeleteAccount(int id)
    {
        // Removes the row from THIS app only. It never deletes the real
        // Microsoft account - that can only be done by the user on Microsoft's site.
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM Accounts WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void InsertLog(LogEntry e)
    {
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO Logs (Time,Category,Message,Level) VALUES ($t,$c,$m,$l)";
        cmd.Parameters.AddWithValue("$t", e.Time.ToString("o"));
        cmd.Parameters.AddWithValue("$c", e.Category); cmd.Parameters.AddWithValue("$m", e.Message);
        cmd.Parameters.AddWithValue("$l", e.LevelValue.ToString());
        cmd.ExecuteNonQuery();
    }

    public List<LogEntry> GetLogs(int days)
    {
        var list = new List<LogEntry>();
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT Id,Time,Category,Message,Level FROM Logs WHERE Time >= $from ORDER BY Id DESC LIMIT 500";
        cmd.Parameters.AddWithValue("$from", DateTime.Now.AddDays(-days).ToString("o"));
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new LogEntry { Id = r.GetInt32(0), Time = DateTime.Parse(r.GetString(1)), Category = r.GetString(2), Message = r.GetString(3), LevelValue = Enum.TryParse<LogLevel>(r.IsDBNull(4) ? "" : r.GetString(4), out var lv) ? lv : LogLevel.Info });
        return list;
    }

    public void PruneLogs(int retentionDays)
    {
        try
        {
            using var c = Connect();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM Logs WHERE Time < $from";
            cmd.Parameters.AddWithValue("$from", DateTime.Now.AddDays(-retentionDays).ToString("o"));
            cmd.ExecuteNonQuery();
        }
        catch { /* pruning is best-effort */ }
    }
}

// ── Entities/Outbox.Db.cs ────────────────────────────────────────────────────────────────────────────────────────────
// OutboxDb: the outbox's migration in offline.db and its statements
//
// Role: PERSISTENCE (offline-app-behaviour-implementation.md §7.1, 7.6.1; offline-transfer-engine-implementation.md §10)
//
//   module load        Register() adds migration 3 through OfflineDb.AddMigration (the download manager's tables are
//                      migration 2, registered the same way), before anything can open the file.
//   wavee-offline-db   every statement below. The host (Outbox.Host.cs) calls them from inside an OfflineDb.Write job, so a
//                      decision and its rows land in one transaction.
//
// A delivered action is deleted in the transaction that settles it; one line goes to outbox_log, a ring of the last 500,
// for diagnostics only. There is no "done" state to clean up, and no foreign key leaves these tables.

using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;

namespace Wavee;

internal static class OutboxDb
{
    /// <summary>The outbox's migration number in offline.db: 1 is the transfer engine, 2 the offline download manager.</summary>
    public const int Schema = 3;
    const int LogKeep = 500, LogTrimEvery = 32;
    static int s_logInserts;   // db thread

    static readonly Action<SqliteConnection, SqliteTransaction> s_step = static (c, tx) =>
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = Migration;
        cmd.ExecuteNonQuery();
    };

    /// <summary>Registers migration 3 when the assembly loads, as the offline manager registers migration 2: before
    /// anything can open the file, so a file at version 3 never reads as TooNew. Idempotent.</summary>
    [ModuleInitializer]
    internal static void Register() => OfflineDb.AddMigration(Schema, "outbox", s_step);

    const string Migration = """
        CREATE TABLE outbox(
          id            INTEGER PRIMARY KEY AUTOINCREMENT,
          key           TEXT    NOT NULL UNIQUE,
          account       TEXT    NOT NULL,
          lane          TEXT    NOT NULL,
          kind          INTEGER NOT NULL,
          target        TEXT    NOT NULL,
          subject       TEXT,
          payload       BLOB    NOT NULL,
          base_revision TEXT,
          depends_on    INTEGER,
          state         INTEGER NOT NULL,
          sent_at_utc   INTEGER,
          attempts      INTEGER NOT NULL DEFAULT 0,
          next_at       INTEGER NOT NULL DEFAULT 0,
          error         INTEGER NOT NULL DEFAULT 0,
          error_detail  TEXT,
          created_at    INTEGER NOT NULL,
          updated_at    INTEGER NOT NULL
        );
        CREATE INDEX ix_outbox_lane ON outbox(account, lane, id);

        CREATE TABLE outbox_log(
          id INTEGER PRIMARY KEY AUTOINCREMENT, account TEXT NOT NULL, kind INTEGER NOT NULL, target TEXT NOT NULL,
          subject TEXT, outcome INTEGER NOT NULL, attempts INTEGER NOT NULL, created_at INTEGER NOT NULL, settled_at INTEGER NOT NULL
        );
        """;

    // ── reads ────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Db thread: are the outbox's tables there? False on a file migration 3 has not reached (migration 2 not
    /// registered yet, a read-only open of a file the lock holder has not migrated).</summary>
    public static bool Present(OfflineDb db, SqliteTransaction? tx)
    {
        SqliteCommand cmd = db.Bind("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='outbox';", tx);
        return cmd.ExecuteScalar() is long n && n > 0;
    }

    /// <summary>Db thread, at start (7.6.1): every row still Sending becomes Uncertain; its answer never arrived.</summary>
    public static int RecoverSending(OfflineDb db, SqliteTransaction tx, long nowUtcMs)
    {
        SqliteCommand cmd = db.Bind("UPDATE outbox SET state=3, updated_at=$now WHERE state=1;", tx);
        cmd.Parameters["$now"].Value = nowUtcMs;
        return cmd.ExecuteNonQuery();
    }

    /// <summary>Db thread: every row of every account, in id order.</summary>
    public static List<PendingAction> LoadAll(OfflineDb db, SqliteTransaction? tx)
    {
        var rows = new List<PendingAction>();
        SqliteCommand cmd = db.Bind(
            "SELECT id, key, account, lane, kind, target, subject, payload, base_revision, depends_on, state, sent_at_utc, attempts, " +
            "next_at, error, error_detail, created_at, updated_at FROM outbox ORDER BY id;", tx);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            rows.Add(new PendingAction
            {
                Id = r.GetInt64(0),
                Key = r.GetString(1),
                Account = r.GetString(2),
                Lane = r.GetString(3),
                Kind = (ActionKind)r.GetInt32(4),
                Target = r.GetString(5),
                Subject = r.IsDBNull(6) ? null : r.GetString(6),
                Payload = r.IsDBNull(7) ? [] : (byte[])r.GetValue(7),
                BaseRevision = r.IsDBNull(8) ? null : r.GetString(8),
                DependsOn = r.IsDBNull(9) ? 0 : r.GetInt64(9),
                State = (ActionState)r.GetInt32(10),
                SentAtUtcMs = r.IsDBNull(11) ? 0 : r.GetInt64(11),
                Attempts = r.GetInt32(12),
                NextAtUtcMs = r.GetInt64(13),
                Error = (ActionError)r.GetInt32(14),
                ErrorDetail = r.IsDBNull(15) ? null : r.GetString(15),
                CreatedAtUtcMs = r.GetInt64(16),
                UpdatedAtUtcMs = r.GetInt64(17),
            });
        }
        return rows;
    }

    /// <summary>Db thread: the newest settled lines of <paramref name="account"/>, newest first (diagnostics).</summary>
    public static List<OutboxLogLine> RecentLog(OfflineDb db, string account, int max)
    {
        var lines = new List<OutboxLogLine>();
        SqliteCommand cmd = db.Bind(
            "SELECT kind, target, subject, outcome, attempts, created_at, settled_at FROM outbox_log WHERE account=$a ORDER BY id DESC LIMIT $n;", null);
        cmd.Parameters["$a"].Value = account;
        cmd.Parameters["$n"].Value = max;
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            lines.Add(new OutboxLogLine((ActionKind)r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), (byte)r.GetInt32(3),
                r.GetInt32(4), r.GetInt64(5), r.GetInt64(6)));
        return lines;
    }

    // ── writes (inside the host's transaction) ───────────────────────────────────────────────────────────────────────

    public static void Insert(OfflineDb db, SqliteTransaction tx, PendingAction a)
    {
        SqliteCommand cmd = db.Bind(
            "INSERT INTO outbox(id, key, account, lane, kind, target, subject, payload, base_revision, depends_on, state, sent_at_utc, attempts, " +
            "next_at, error, error_detail, created_at, updated_at) VALUES ($id, $key, $account, $lane, $kind, $target, $subject, $payload, " +
            "$base, $dep, $state, $sent, $attempts, $next, $error, $detail, $created, $updated);", tx);
        Bind(cmd, a);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Every mutable column of <paramref name="a"/> (state, times, counters, error, payload, the mapped target).</summary>
    public static void Update(OfflineDb db, SqliteTransaction tx, PendingAction a)
    {
        SqliteCommand cmd = db.Bind(
            "UPDATE outbox SET key=$key, account=$account, lane=$lane, kind=$kind, target=$target, subject=$subject, payload=$payload, " +
            "base_revision=$base, depends_on=$dep, state=$state, sent_at_utc=$sent, attempts=$attempts, next_at=$next, error=$error, " +
            "error_detail=$detail, created_at=$created, updated_at=$updated WHERE id=$id;", tx);
        Bind(cmd, a);
        cmd.ExecuteNonQuery();
    }

    public static void Delete(OfflineDb db, SqliteTransaction tx, long id)
    {
        SqliteCommand cmd = db.Bind("DELETE FROM outbox WHERE id=$id;", tx);
        cmd.Parameters["$id"].Value = id;
        cmd.ExecuteNonQuery();
    }

    /// <summary>One settled line; every 32nd insert trims the ring to its last 500.</summary>
    public static void Log(OfflineDb db, SqliteTransaction tx, PendingAction a, byte outcome, int attempts, long settledUtcMs)
    {
        SqliteCommand cmd = db.Bind(
            "INSERT INTO outbox_log(account, kind, target, subject, outcome, attempts, created_at, settled_at) " +
            "VALUES ($account, $kind, $target, $subject, $outcome, $attempts, $created, $settled);", tx);
        cmd.Parameters["$account"].Value = a.Account;
        cmd.Parameters["$kind"].Value = (int)a.Kind;
        cmd.Parameters["$target"].Value = a.Target;
        cmd.Parameters["$subject"].Value = (object?)a.Subject ?? DBNull.Value;
        cmd.Parameters["$outcome"].Value = (int)outcome;
        cmd.Parameters["$attempts"].Value = attempts;
        cmd.Parameters["$created"].Value = a.CreatedAtUtcMs;
        cmd.Parameters["$settled"].Value = settledUtcMs;
        cmd.ExecuteNonQuery();
        if (++s_logInserts % LogTrimEvery != 0) return;
        SqliteCommand trim = db.Bind("DELETE FROM outbox_log WHERE id <= (SELECT MAX(id) FROM outbox_log) - " +
            LogKeep.ToString(CultureInfo.InvariantCulture) + ";", tx);
        trim.ExecuteNonQuery();
    }

    static void Bind(SqliteCommand cmd, PendingAction a)
    {
        cmd.Parameters["$id"].Value = a.Id;
        cmd.Parameters["$key"].Value = a.Key;
        cmd.Parameters["$account"].Value = a.Account;
        cmd.Parameters["$lane"].Value = a.Lane;
        cmd.Parameters["$kind"].Value = (int)a.Kind;
        cmd.Parameters["$target"].Value = a.Target;
        cmd.Parameters["$subject"].Value = (object?)a.Subject ?? DBNull.Value;
        cmd.Parameters["$payload"].Value = a.Payload;
        cmd.Parameters["$base"].Value = (object?)a.BaseRevision ?? DBNull.Value;
        cmd.Parameters["$dep"].Value = a.DependsOn == 0 ? DBNull.Value : a.DependsOn;
        cmd.Parameters["$state"].Value = (int)a.State;
        cmd.Parameters["$sent"].Value = a.SentAtUtcMs == 0 ? DBNull.Value : a.SentAtUtcMs;
        cmd.Parameters["$attempts"].Value = a.Attempts;
        cmd.Parameters["$next"].Value = a.NextAtUtcMs;
        cmd.Parameters["$error"].Value = (int)a.Error;
        cmd.Parameters["$detail"].Value = (object?)a.ErrorDetail ?? DBNull.Value;
        cmd.Parameters["$created"].Value = a.CreatedAtUtcMs;
        cmd.Parameters["$updated"].Value = a.UpdatedAtUtcMs;
    }
}

/// <summary>One line of outbox_log (or of the memory ring when no file is attached).</summary>
internal readonly record struct OutboxLogLine(ActionKind Kind, string Target, string? Subject, byte Outcome, int Attempts, long CreatedAtUtcMs, long SettledAtUtcMs);

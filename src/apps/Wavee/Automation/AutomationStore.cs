using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Wavee.Sdk.Host;

namespace Wavee;

internal enum AutomationTable
{
    Rule, Target, SourceMember, Membership, Work, Checkpoint, Preview, Command,
}

internal readonly record struct AutomationRecord(AutomationTable Table, string Id, JsonObject Value);
internal readonly record struct AutomationWrite(AutomationTable Table, string Id, JsonObject? Value);

/// <summary>Profile-local automation storage. A committed batch is visible before a provider call can start.</summary>
internal static class AutomationStore
{
    const int SchemaVersion = 1;
    const int NonceSize = 12;
    const int TagSize = 16;
    static readonly SemaphoreSlim Writer = new(1);
    static readonly string[] Tables =
    [
        "rule", "target", "source_member", "membership", "work", "checkpoint", "preview", "command",
    ];

    internal static Task<AutomationRecord[]> LoadAsync(string account, CancellationToken ct)
        => RunAsync(account, (db, accountKey, cipher) =>
        {
            var records = new List<AutomationRecord>();
            for (int index = 0; index < Tables.Length; index++)
            {
                string table = Tables[index];
                using var command = db.CreateCommand();
                command.CommandText = $"SELECT record_key, payload FROM {table} WHERE account = $account ORDER BY record_key";
                command.Parameters.AddWithValue("$account", accountKey);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    string key = reader.GetString(0);
                    byte[] payload = reader.GetFieldValue<byte[]>(1);
                    JsonObject document = Open(cipher, payload, accountKey, table, key);
                    string id = HostWire.String(document, "id") ?? throw new InvalidDataException("Automation record has no identity.");
                    if (document["value"] is not JsonObject value)
                        throw new InvalidDataException("Automation record has no value.");
                    records.Add(new AutomationRecord((AutomationTable)index, id, value));
                }
            }
            return records.ToArray();
        }, ct);

    internal static Task ApplyAsync(string account, IReadOnlyList<AutomationWrite> writes, CancellationToken ct)
    {
        if (writes.Count == 0) return Task.CompletedTask;
        // The caller can keep editing its live objects while the serialized writer drains the queue.
        var batch = writes.Select(write => write with { Value = (JsonObject?)write.Value?.DeepClone() }).ToArray();
        return RunAsync(account, (db, accountKey, cipher) =>
        {
            using var transaction = db.BeginTransaction();
            foreach (var write in batch)
            {
                string table = Tables[(int)write.Table];
                string key = Key(write.Id);
                using var command = db.CreateCommand();
                command.Transaction = transaction;
                command.Parameters.AddWithValue("$account", accountKey);
                command.Parameters.AddWithValue("$key", key);
                if (write.Value is null)
                    command.CommandText = $"DELETE FROM {table} WHERE account = $account AND record_key = $key";
                else
                {
                    command.CommandText = $"""
                        INSERT INTO {table}(account, record_key, payload) VALUES($account, $key, $payload)
                        ON CONFLICT(account, record_key) DO UPDATE SET payload = excluded.payload
                        """;
                    command.Parameters.AddWithValue("$payload", Seal(cipher, write, accountKey, table, key));
                }
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            return true;
        }, ct);
    }

    static Task<T> RunAsync<T>(string account, Func<SqliteConnection, string, AesGcm, T> action, CancellationToken ct)
    {
        string path = Path.Combine(Platform.LocalFolder, "automation", "automation.db");
        return Task.Run(async () =>
        {
            await Writer.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var db = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false, DefaultTimeout = 5,
                }.ToString());
                db.Open();
                Execute(db, null, "PRAGMA journal_mode=WAL");
                Execute(db, null, "PRAGMA synchronous=FULL");
                byte[] dek = ReadOrCreateKey(db);
                try
                {
                    using var cipher = new AesGcm(dek, TagSize);
                    return action(db, Key(account), cipher);
                }
                finally { CryptographicOperations.ZeroMemory(dek); }
            }
            finally { Writer.Release(); }
        }, ct);
    }

    static byte[] ReadOrCreateKey(SqliteConnection db)
    {
        using var version = db.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        long schema = Convert.ToInt64(version.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        if (schema == SchemaVersion)
        {
            using var select = db.CreateCommand();
            select.CommandText = "SELECT value FROM protection WHERE name = 'dek'";
            return select.ExecuteScalar() is byte[] protectedKey
                ? new DpapiProtector().Unprotect(protectedKey)
                : throw new InvalidDataException("Automation database has no profile key.");
        }
        if (schema != 0) throw new InvalidDataException("Automation database schema is newer than this app.");
        byte[] key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var transaction = db.BeginTransaction();
            Execute(db, transaction, "CREATE TABLE protection(name TEXT PRIMARY KEY, value BLOB NOT NULL) WITHOUT ROWID");
            foreach (string table in Tables)
                Execute(db, transaction, $"""
                    CREATE TABLE {table}(
                        account TEXT NOT NULL, record_key TEXT NOT NULL, payload BLOB NOT NULL,
                        PRIMARY KEY(account, record_key)
                    ) WITHOUT ROWID
                    """);
            using var insert = db.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO protection(name, value) VALUES('dek', $value)";
            insert.Parameters.AddWithValue("$value", new DpapiProtector().Protect(key));
            insert.ExecuteNonQuery();
            Execute(db, transaction, $"PRAGMA user_version={SchemaVersion}");
            transaction.Commit();
            return key;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }
    }

    static byte[] Seal(AesGcm cipher, AutomationWrite write, string account, string table, string key)
    {
        var json = new JsonObject { ["id"] = write.Id, ["value"] = write.Value!.DeepClone() };
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(json, HostWire.ObjectType);
        try
        {
            byte[] payload = new byte[NonceSize + TagSize + plaintext.Length];
            Span<byte> nonce = payload.AsSpan(0, NonceSize);
            RandomNumberGenerator.Fill(nonce);
            cipher.Encrypt(nonce, plaintext, payload.AsSpan(NonceSize + TagSize), payload.AsSpan(NonceSize, TagSize),
                AssociatedData(account, table, key));
            return payload;
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    static JsonObject Open(AesGcm cipher, byte[] payload, string account, string table, string key)
    {
        if (payload.Length <= NonceSize + TagSize) throw new InvalidDataException("Automation record is truncated.");
        byte[] plaintext = new byte[payload.Length - NonceSize - TagSize];
        try
        {
            cipher.Decrypt(payload.AsSpan(0, NonceSize), payload.AsSpan(NonceSize + TagSize),
                payload.AsSpan(NonceSize, TagSize), plaintext, AssociatedData(account, table, key));
            return JsonSerializer.Deserialize(plaintext, HostWire.ObjectType)
                ?? throw new InvalidDataException("Automation record is empty.");
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    static string Key(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    static byte[] AssociatedData(string account, string table, string key)
        => Encoding.UTF8.GetBytes(account + "/" + table + "/" + key);

    static void Execute(SqliteConnection db, SqliteTransaction? transaction, string sql)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}

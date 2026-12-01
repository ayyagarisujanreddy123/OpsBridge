using Microsoft.Data.Sqlite;
using System.Globalization;

namespace OpsBridge;

/// <summary>
/// Local portfolio repository: parameterized SQL, SQLite WAL, unique source identities,
/// short transactions and an append-only audit trail. Each operation opens its own connection.
/// </summary>
public sealed class CaseRepository
{
    private readonly string _connectionString;

    public CaseRepository(string databaseFile)
    {
        var fullPath = Path.GetFullPath(databaseFile);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = 10
        }.ToString();
        Initialize();
    }

    private SqliteConnection Connect()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private void Initialize()
    {
        using var db = Connect();
        using var command = db.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS items (
                id TEXT PRIMARY KEY, title TEXT NOT NULL,
                source_system TEXT NOT NULL COLLATE NOCASE,
                external_id TEXT NOT NULL COLLATE NOCASE,
                description TEXT NULL,
                priority TEXT NOT NULL,
                assigned_to TEXT NULL,
                category TEXT NOT NULL,
                status TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                UNIQUE (source_system, external_id)
            );
            CREATE TABLE IF NOT EXISTS audit_entries (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                item_id TEXT NOT NULL REFERENCES items(id),
                event_type TEXT NOT NULL,
                old_value TEXT NULL,
                new_value TEXT NULL,
                reason TEXT NULL,
                occurred_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_items_status ON items(status);
            CREATE INDEX IF NOT EXISTS idx_items_updated ON items(updated_at);
            CREATE INDEX IF NOT EXISTS idx_audit_item ON audit_entries(item_id, id DESC);
            """;
        command.ExecuteNonQuery();
    }

    private static SqliteCommand Sql(SqliteConnection db, SqliteTransaction? tx,
        string sql, params (string Key, object? Value)[] values)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (key, value) in values)
            cmd.Parameters.AddWithValue(key, value ?? DBNull.Value);
        return cmd;
    }

    private static string Now() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private static Item ReadItem(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(0)), r.GetString(1), r.GetString(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6), r.GetString(7), r.GetString(8),
        DateTimeOffset.Parse(r.GetString(9), CultureInfo.InvariantCulture),
        DateTimeOffset.Parse(r.GetString(10), CultureInfo.InvariantCulture));

    private const string ItemColumns = "id, title, source_system, external_id, description, priority, assigned_to, category, status, created_at, updated_at";

    private static Item? GetItem(SqliteConnection db, SqliteTransaction? tx, string where,
        params (string Key, object? Value)[] args)
    {
        using var cmd = Sql(db, tx, $"SELECT {ItemColumns} FROM items WHERE {where} LIMIT 1", args);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadItem(reader) : null;
    }

    public Item? Get(Guid id)
    {
        using var db = Connect();
        return GetItem(db, null, "id = @id", ("@id", id.ToString()));
    }

    public IReadOnlyList<Item> List(string? status, string? priority, string? search)
    {
        using var db = Connect();
        using var cmd = Sql(db, null, $"""
            SELECT {ItemColumns} FROM items
            WHERE (@status IS NULL OR status = @status)
              AND (@priority IS NULL OR priority = @priority)
              AND (@search IS NULL OR title LIKE @search OR external_id LIKE @search OR source_system LIKE @search)
            ORDER BY CASE priority WHEN 'urgent' THEN 0 WHEN 'high' THEN 1 WHEN 'normal' THEN 2 ELSE 3 END,
                     updated_at DESC LIMIT 250
            """, ("@status", status), ("@priority", priority),
                  ("@search", string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%"));
        using var r = cmd.ExecuteReader();
        var rows = new List<Item>();
        while (r.Read()) rows.Add(ReadItem(r));
        return rows;
    }

    public CreateItemResult Create(NewItemRequest input)
    {
        if (!Workflow.TryValidate(input, out var error)) throw new ArgumentException(error);
        using var db = Connect();
        using var tx = db.BeginTransaction();
        var id = Guid.NewGuid();
        var timestamp = Now();
        var source = input.SourceSystem!.Trim();
        var external = input.ExternalId!.Trim();
        using var insert = Sql(db, tx, """
            INSERT INTO items (id, title, source_system, external_id, description, priority,
                               assigned_to, category, status, created_at, updated_at)
            VALUES (@id, @title, @source, @external, @description, @priority,
                    @assignee, @category, 'new', @created, @updated)
            ON CONFLICT(source_system, external_id) DO NOTHING
            """, ("@id", id.ToString()), ("@title", input.Title!.Trim()),
                 ("@source", source), ("@external", external),
                 ("@description", input.Description?.Trim()),
                 ("@priority", (input.Priority ?? "normal").Trim().ToLowerInvariant()),
                 ("@assignee", string.IsNullOrWhiteSpace(input.AssignedTo) ? null : input.AssignedTo.Trim()),
                 ("@category", string.IsNullOrWhiteSpace(input.Category) ? "general" : input.Category.Trim()),
                 ("@created", timestamp), ("@updated", timestamp));
        var created = insert.ExecuteNonQuery() == 1;
        if (created)
            AddAudit(db, tx, id, "created", null, "new", "Received from " + source, timestamp);
        var item = GetItem(db, tx, "source_system = @source AND external_id = @external",
            ("@source", source), ("@external", external))!;
        tx.Commit();
        return new CreateItemResult(item, created);
    }

    private static void AddAudit(SqliteConnection db, SqliteTransaction tx, Guid id,
        string type, string? old, string? next, string? reason, string timestamp)
    {
        using var cmd = Sql(db, tx, """
            INSERT INTO audit_entries(item_id, event_type, old_value, new_value, reason, occurred_at)
            VALUES (@id, @type, @old, @new, @reason, @occurred)
            """, ("@id", id.ToString()), ("@type", type), ("@old", old),
                 ("@new", next), ("@reason", reason), ("@occurred", timestamp));
        cmd.ExecuteNonQuery();
    }

    public ChangeResult ChangeStatus(Guid id, string? target, string? reason)
    {
        var next = target?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(next) || !Workflow.Statuses.Contains(next))
            return new ChangeResult(false, "Unknown status.", null);
        if (reason is { Length: > 300 })
            return new ChangeResult(false, "Reason is too long.", null);
        using var db = Connect();
        using var tx = db.BeginTransaction();
        var current = GetItem(db, tx, "id = @id", ("@id", id.ToString()));
        if (current is null) return new ChangeResult(false, "Work item not found.", null);
        if (!Workflow.CanTransition(current.Status, next))
            return new ChangeResult(false, $"Cannot change {current.Status} to {next}.", current);
        var timestamp = Now();
        using var update = Sql(db, tx,
            "UPDATE items SET status=@status, updated_at=@updated WHERE id=@id",
            ("@status", next), ("@updated", timestamp), ("@id", id.ToString()));
        update.ExecuteNonQuery();
        AddAudit(db, tx, id, "status_changed", current.Status, next, reason?.Trim(), timestamp);
        var item = GetItem(db, tx, "id = @id", ("@id", id.ToString()))!;
        tx.Commit();
        return new ChangeResult(true, null, item);
    }

    public ChangeResult Assign(Guid id, string? assignedTo)
    {
        var assignee = assignedTo?.Trim();
        if (assignee is { Length: > 80 })
            return new ChangeResult(false, "Assignee name is too long.", null);
        using var db = Connect();
        using var tx = db.BeginTransaction();
        var current = GetItem(db, tx, "id = @id", ("@id", id.ToString()));
        if (current is null) return new ChangeResult(false, "Work item not found.", null);
        assignee = string.IsNullOrEmpty(assignee) ? null : assignee;
        if (string.Equals(current.AssignedTo, assignee, StringComparison.Ordinal))
            return new ChangeResult(false, "Assignee already matches.", current);
        var timestamp = Now();
        using var update = Sql(db, tx,
            "UPDATE items SET assigned_to=@assignee, updated_at=@updated WHERE id=@id",
            ("@assignee", assignee), ("@updated", timestamp), ("@id", id.ToString()));
        update.ExecuteNonQuery();
        AddAudit(db, tx, id, "assigned", current.AssignedTo, assignee, null, timestamp);
        var item = GetItem(db, tx, "id = @id", ("@id", id.ToString()))!;
        tx.Commit();
        return new ChangeResult(true, null, item);
    }

    private static AuditEntry ReadAudit(SqliteDataReader r) => new(
        r.GetInt64(0), Guid.Parse(r.GetString(1)), r.IsDBNull(2) ? null : r.GetString(2),
        r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
        r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6),
        DateTimeOffset.Parse(r.GetString(7), CultureInfo.InvariantCulture));

    private IReadOnlyList<AuditEntry> AuditCore(Guid? id, int limit)
    {
        using var db = Connect();
        using var cmd = Sql(db, null, """
            SELECT a.id, a.item_id, i.title, a.event_type, a.old_value, a.new_value, a.reason, a.occurred_at
            FROM audit_entries a JOIN items i ON i.id=a.item_id
            WHERE (@item IS NULL OR a.item_id=@item)
            ORDER BY a.id DESC LIMIT @limit
            """, ("@item", id?.ToString()), ("@limit", Math.Clamp(limit, 1, 200)));
        using var r = cmd.ExecuteReader();
        var rows = new List<AuditEntry>();
        while (r.Read()) rows.Add(ReadAudit(r));
        return rows;
    }

    public IReadOnlyList<AuditEntry> Audit(int limit = 50) => AuditCore(null, limit);
    public IReadOnlyList<AuditEntry> History(Guid id) => AuditCore(id, 100);

    public QueueMetrics Metrics()
    {
        using var db = Connect();
        int Scalar(string sql) { using var cmd = Sql(db, null, sql); return Convert.ToInt32(cmd.ExecuteScalar() ?? 0); }
        Dictionary<string,int> Grouped(string field)
        {
            using var cmd = Sql(db, null, $"SELECT {field}, COUNT(*) FROM items GROUP BY {field}");
            using var reader = cmd.ExecuteReader();
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            while (reader.Read()) result[reader.GetString(0)] = reader.GetInt32(1);
            return result;
        }
        using var activity = Sql(db, null,
            "SELECT COUNT(*) FROM audit_entries WHERE occurred_at >= @cutoff",
            ("@cutoff", DateTimeOffset.UtcNow.AddDays(-1).ToString("O", CultureInfo.InvariantCulture)));
        var activityCount = Convert.ToInt32(activity.ExecuteScalar() ?? 0);
        return new QueueMetrics(
            Scalar("SELECT COUNT(*) FROM items"), Grouped("status"), Grouped("priority"),
            Scalar("SELECT COUNT(*) FROM items WHERE assigned_to IS NULL OR TRIM(assigned_to) = ''"),
            activityCount);
    }
}

using System.Globalization;
using System.Text.Json;
using Lab6.Shared.DTOs;
using Microsoft.Data.Sqlite;

namespace Client.Data
{
    /// <summary>
    /// Disk-backed SQLite store for cached inventory, durable Outbox operations, and conflict logs.
    /// </summary>
    public class LocalDatabase
    {
        private readonly object _dbLock = new();
        private readonly string _connectionString;

        public string DatabasePath { get; }

        public LocalDatabase(string branchId, string? dataDirectory = null)
        {
            if (string.IsNullOrWhiteSpace(branchId))
            {
                throw new ArgumentException("BranchId must not be empty.", nameof(branchId));
            }

            string baseDir = string.IsNullOrWhiteSpace(dataDirectory)
                ? GetDefaultDataDirectory()
                : dataDirectory;

            Directory.CreateDirectory(baseDir);

            string safeBranch = string.Concat(
                branchId.Trim().Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_'));
            DatabasePath = Path.Combine(baseDir, $"branch_{safeBranch}.db");
            _connectionString = $"Data Source={DatabasePath};Pooling=False";

            InitializeSchema();
        }

        public static string GetDefaultDataDirectory()
        {
            string? envDir = Environment.GetEnvironmentVariable("CLIENT_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(envDir))
            {
                return envDir.Trim();
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Lab6.OfflineInventory");
        }

        public static void SaveSessionConfig(string dataDirectory, ClientSessionConfig config)
        {
            Directory.CreateDirectory(dataDirectory);
            string path = Path.Combine(dataDirectory, "client_session.json");
            config.LastSavedAtUtc = DateTime.UtcNow;
            string json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }

        public static ClientSessionConfig? LoadSessionConfig(string dataDirectory)
        {
            string path = Path.Combine(dataDirectory, "client_session.json");
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                string json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<ClientSessionConfig>(json);
            }
            catch
            {
                return null;
            }
        }

        private void InitializeSchema()
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    PRAGMA journal_mode=WAL;
                    PRAGMA synchronous=FULL;

                    CREATE TABLE IF NOT EXISTS LocalProducts (
                        Sku TEXT PRIMARY KEY,
                        Name TEXT NOT NULL,
                        Quantity INTEGER NOT NULL,
                        NameVersion INTEGER NOT NULL,
                        StockVersion INTEGER NOT NULL,
                        UpdatedAtUtc TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS OutboxOperations (
                        OperationId TEXT PRIMARY KEY,
                        BranchId TEXT NOT NULL,
                        Sku TEXT NOT NULL,
                        OperationType TEXT NOT NULL,
                        QuantityDelta INTEGER NOT NULL,
                        NewName TEXT NULL,
                        BaseNameVersion INTEGER NOT NULL,
                        Note TEXT NULL,
                        Status TEXT NOT NULL,
                        ErrorMessage TEXT NULL,
                        CreatedAtUtc TEXT NOT NULL,
                        SyncedAtUtc TEXT NULL
                    );

                    CREATE INDEX IF NOT EXISTS IX_Outbox_Status_Created
                        ON OutboxOperations (Status, CreatedAtUtc);

                    CREATE TABLE IF NOT EXISTS LocalTransactions (
                        OperationId TEXT PRIMARY KEY,
                        BranchId TEXT NOT NULL,
                        Sku TEXT NOT NULL,
                        OperationType TEXT NOT NULL,
                        QuantityDelta INTEGER NOT NULL,
                        NewName TEXT NULL,
                        Note TEXT NULL,
                        CreatedAtUtc TEXT NOT NULL,
                        AppliedAtUtc TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS LocalConflicts (
                        ConflictId TEXT PRIMARY KEY,
                        OperationId TEXT NOT NULL UNIQUE,
                        BranchId TEXT NOT NULL,
                        Sku TEXT NOT NULL,
                        ClientProposedName TEXT NOT NULL,
                        ServerCurrentName TEXT NOT NULL,
                        BaseNameVersion INTEGER NOT NULL,
                        ServerNameVersion INTEGER NOT NULL,
                        Status TEXT NOT NULL,
                        Resolution TEXT NULL,
                        WinningName TEXT NULL,
                        ResolvedByBranchId TEXT NULL,
                        DetectedAtUtc TEXT NOT NULL,
                        ResolvedAtUtc TEXT NULL
                    );
                    """;
                cmd.ExecuteNonQuery();
            }
        }

        public void SaveSnapshot(SyncSnapshotResponse snapshot)
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var tx = conn.BeginTransaction();

                ExecuteNonQuery(conn, tx, "DELETE FROM LocalProducts;");
                foreach (ProductDto p in snapshot.Products)
                {
                    UpsertProductInternal(conn, tx, p);
                }

                ExecuteNonQuery(conn, tx, "DELETE FROM LocalTransactions;");
                foreach (TransactionRecordDto record in snapshot.RecentTransactions)
                {
                    UpsertTransactionInternal(conn, tx, record);
                }

                ExecuteNonQuery(conn, tx, "DELETE FROM LocalConflicts;");
                foreach (ConflictDto conflict in snapshot.Conflicts)
                {
                    UpsertConflictInternal(conn, tx, conflict);
                }

                tx.Commit();
            }
        }

        public void ApplyServerProductUpdate(ProductUpdatedNotification notification)
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var tx = conn.BeginTransaction();

                UpsertProductInternal(conn, tx, notification.Product);
                if (notification.Transaction is not null)
                {
                    UpsertTransactionInternal(conn, tx, notification.Transaction);
                }

                tx.Commit();
            }
        }

        public void EnqueueOperation(InventoryOperationDto op)
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var tx = conn.BeginTransaction();

                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO OutboxOperations
                        (OperationId, BranchId, Sku, OperationType, QuantityDelta, NewName, BaseNameVersion, Note, Status, CreatedAtUtc)
                    VALUES
                        (@OperationId, @BranchId, @Sku, @OperationType, @QuantityDelta, @NewName, @BaseNameVersion, @Note, 'PENDING', @CreatedAtUtc);
                    """;
                cmd.Parameters.AddWithValue("@OperationId", op.OperationId);
                cmd.Parameters.AddWithValue("@BranchId", op.BranchId);
                cmd.Parameters.AddWithValue("@Sku", op.Sku);
                cmd.Parameters.AddWithValue("@OperationType", op.OperationType);
                cmd.Parameters.AddWithValue("@QuantityDelta", op.QuantityDelta);
                cmd.Parameters.AddWithValue("@NewName", (object?)op.NewName ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@BaseNameVersion", op.BaseNameVersion);
                cmd.Parameters.AddWithValue("@Note", (object?)op.Note ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@CreatedAtUtc", ToIso(op.CreatedAtUtc));
                cmd.ExecuteNonQuery();

                tx.Commit();
            }
        }

        public List<InventoryOperationDto> GetPendingOperations()
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    SELECT OperationId, BranchId, Sku, OperationType, QuantityDelta, NewName, BaseNameVersion, Note, CreatedAtUtc
                    FROM OutboxOperations
                    WHERE Status = 'PENDING'
                    ORDER BY rowid ASC;
                    """;

                using SqliteDataReader reader = cmd.ExecuteReader();
                var list = new List<InventoryOperationDto>();
                while (reader.Read())
                {
                    list.Add(new InventoryOperationDto
                    {
                        OperationId = reader.GetString(0),
                        BranchId = reader.GetString(1),
                        Sku = reader.GetString(2),
                        OperationType = reader.GetString(3),
                        QuantityDelta = reader.GetInt32(4),
                        NewName = reader.IsDBNull(5) ? null : reader.GetString(5),
                        BaseNameVersion = reader.GetInt32(6),
                        Note = reader.IsDBNull(7) ? null : reader.GetString(7),
                        CreatedAtUtc = FromIso(reader.GetString(8))
                    });
                }
                return list;
            }
        }

        public List<OutboxItemView> GetAllOutboxOperations(int limit = 500)
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    SELECT OperationId, BranchId, Sku, OperationType, QuantityDelta, NewName,
                           BaseNameVersion, Note, Status, ErrorMessage, CreatedAtUtc, SyncedAtUtc
                    FROM OutboxOperations
                    ORDER BY rowid DESC
                    LIMIT @Limit;
                    """;
                cmd.Parameters.AddWithValue("@Limit", limit);

                using SqliteDataReader reader = cmd.ExecuteReader();
                var list = new List<OutboxItemView>();
                while (reader.Read())
                {
                    list.Add(new OutboxItemView
                    {
                        OperationId = reader.GetString(0),
                        BranchId = reader.GetString(1),
                        Sku = reader.GetString(2),
                        OperationType = reader.GetString(3),
                        QuantityDelta = reader.GetInt32(4),
                        NewName = reader.IsDBNull(5) ? null : reader.GetString(5),
                        BaseNameVersion = reader.GetInt32(6),
                        Note = reader.IsDBNull(7) ? null : reader.GetString(7),
                        Status = reader.GetString(8),
                        ErrorMessage = reader.IsDBNull(9) ? null : reader.GetString(9),
                        CreatedAtUtc = FromIso(reader.GetString(10)),
                        SyncedAtUtc = reader.IsDBNull(11) ? null : FromIso(reader.GetString(11))
                    });
                }
                return list;
            }
        }

        public void MarkOperationSynced(string operationId, ProductDto? updatedProduct)
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var tx = conn.BeginTransaction();

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        UPDATE OutboxOperations
                        SET Status = 'SYNCED',
                            ErrorMessage = NULL,
                            SyncedAtUtc = @SyncedAtUtc
                        WHERE OperationId = @OperationId;
                        """;
                    cmd.Parameters.AddWithValue("@SyncedAtUtc", ToIso(DateTime.UtcNow));
                    cmd.Parameters.AddWithValue("@OperationId", operationId);
                    cmd.ExecuteNonQuery();
                }

                if (updatedProduct is not null)
                {
                    UpsertProductInternal(conn, tx, updatedProduct);
                }

                tx.Commit();
            }
        }

        public void MarkOperationConflict(string operationId, ConflictDto conflict, ProductDto? serverProduct)
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var tx = conn.BeginTransaction();

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        UPDATE OutboxOperations
                        SET Status = 'CONFLICT',
                            ErrorMessage = @ErrorMessage,
                            SyncedAtUtc = @SyncedAtUtc
                        WHERE OperationId = @OperationId;
                        """;
                    cmd.Parameters.AddWithValue("@ErrorMessage", $"Conflict {conflict.ConflictId}");
                    cmd.Parameters.AddWithValue("@SyncedAtUtc", ToIso(DateTime.UtcNow));
                    cmd.Parameters.AddWithValue("@OperationId", operationId);
                    cmd.ExecuteNonQuery();
                }

                UpsertConflictInternal(conn, tx, conflict);

                if (serverProduct is not null)
                {
                    UpsertProductInternal(conn, tx, serverProduct);
                }

                tx.Commit();
            }
        }

        public void MarkOperationError(string operationId, string errorMessage)
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var tx = conn.BeginTransaction();

                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE OutboxOperations
                    SET Status = 'ERROR',
                        ErrorMessage = @ErrorMessage
                    WHERE OperationId = @OperationId;
                    """;
                cmd.Parameters.AddWithValue("@ErrorMessage", errorMessage);
                cmd.Parameters.AddWithValue("@OperationId", operationId);
                cmd.ExecuteNonQuery();

                tx.Commit();
            }
        }

        public void MarkConflictResolved(ConflictResolveResponse response)
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var tx = conn.BeginTransaction();

                if (response.ResolvedConflict is not null)
                {
                    UpsertConflictInternal(conn, tx, response.ResolvedConflict);
                }

                if (response.UpdatedProduct is not null)
                {
                    UpsertProductInternal(conn, tx, response.UpdatedProduct);
                }

                tx.Commit();
            }
        }

        public List<LocalProductView> GetEffectiveProducts()
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();

                var products = new List<ProductDto>();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = """
                        SELECT Sku, Name, Quantity, NameVersion, StockVersion, UpdatedAtUtc
                        FROM LocalProducts
                        ORDER BY Sku ASC;
                        """;
                    using SqliteDataReader reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        products.Add(new ProductDto
                        {
                            Sku = reader.GetString(0),
                            Name = reader.GetString(1),
                            Quantity = reader.GetInt32(2),
                            NameVersion = reader.GetInt32(3),
                            StockVersion = reader.GetInt32(4),
                            UpdatedAtUtc = FromIso(reader.GetString(5))
                        });
                    }
                }

                var pendingDeltas = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var pendingRenames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                using (var pendingCmd = conn.CreateCommand())
                {
                    pendingCmd.CommandText = """
                        SELECT Sku, OperationType, QuantityDelta, NewName
                        FROM OutboxOperations
                        WHERE Status = 'PENDING'
                        ORDER BY rowid ASC;
                        """;
                    using SqliteDataReader reader = pendingCmd.ExecuteReader();
                    while (reader.Read())
                    {
                        string sku = reader.GetString(0);
                        string opType = reader.GetString(1);
                        int delta = reader.GetInt32(2);
                        string? newName = reader.IsDBNull(3) ? null : reader.GetString(3);

                        if (delta != 0)
                        {
                            pendingDeltas[sku] = pendingDeltas.GetValueOrDefault(sku) + delta;
                        }

                        if (string.Equals(opType, OperationTypes.Rename, StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrWhiteSpace(newName))
                        {
                            pendingRenames[sku] = newName;
                        }
                    }
                }

                var views = new List<LocalProductView>(products.Count);
                foreach (ProductDto p in products)
                {
                    int delta = pendingDeltas.GetValueOrDefault(p.Sku);
                    string effectiveName = pendingRenames.TryGetValue(p.Sku, out string? pendingName)
                        ? pendingName
                        : p.Name;

                    views.Add(new LocalProductView
                    {
                        Sku = p.Sku,
                        ServerName = p.Name,
                        EffectiveName = effectiveName,
                        ServerQuantity = p.Quantity,
                        PendingDelta = delta,
                        EffectiveQuantity = p.Quantity + delta,
                        NameVersion = p.NameVersion,
                        StockVersion = p.StockVersion,
                        UpdatedAtUtc = p.UpdatedAtUtc
                    });
                }

                return views;
            }
        }

        public LocalProductView? GetEffectiveProduct(string sku)
        {
            return GetEffectiveProducts()
                .FirstOrDefault(p => string.Equals(p.Sku, sku, StringComparison.OrdinalIgnoreCase));
        }

        public (int Pending, int Synced, int Conflict, int Error) GetOutboxCounts()
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    SELECT Status, COUNT(1)
                    FROM OutboxOperations
                    GROUP BY Status;
                    """;

                int pending = 0, synced = 0, conflict = 0, error = 0;
                using SqliteDataReader reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string status = reader.GetString(0);
                    int count = reader.GetInt32(1);
                    switch (status)
                    {
                        case "PENDING": pending = count; break;
                        case "SYNCED": synced = count; break;
                        case "CONFLICT": conflict = count; break;
                        case "ERROR": error = count; break;
                    }
                }

                return (pending, synced, conflict, error);
            }
        }

        public List<ConflictDto> GetAllConflicts()
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    SELECT ConflictId, OperationId, BranchId, Sku,
                           ClientProposedName, ServerCurrentName, BaseNameVersion, ServerNameVersion,
                           Status, Resolution, WinningName, ResolvedByBranchId, DetectedAtUtc, ResolvedAtUtc
                    FROM LocalConflicts
                    ORDER BY DetectedAtUtc DESC;
                    """;

                using SqliteDataReader reader = cmd.ExecuteReader();
                var list = new List<ConflictDto>();
                while (reader.Read())
                {
                    list.Add(new ConflictDto
                    {
                        ConflictId = reader.GetString(0),
                        OperationId = reader.GetString(1),
                        BranchId = reader.GetString(2),
                        Sku = reader.GetString(3),
                        ClientProposedName = reader.GetString(4),
                        ServerCurrentName = reader.GetString(5),
                        BaseNameVersion = reader.GetInt32(6),
                        ServerNameVersion = reader.GetInt32(7),
                        Status = reader.GetString(8),
                        Resolution = reader.IsDBNull(9) ? null : reader.GetString(9),
                        WinningName = reader.IsDBNull(10) ? null : reader.GetString(10),
                        ResolvedByBranchId = reader.IsDBNull(11) ? null : reader.GetString(11),
                        DetectedAtUtc = FromIso(reader.GetString(12)),
                        ResolvedAtUtc = reader.IsDBNull(13) ? null : FromIso(reader.GetString(13))
                    });
                }
                return list;
            }
        }

        public List<ConflictDto> GetPendingConflicts()
        {
            return GetAllConflicts()
                .Where(c => string.Equals(c.Status, "PENDING", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        public int GetBranchSyncedTransactionCount(string branchId)
        {
            lock (_dbLock)
            {
                using var conn = OpenConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    SELECT COUNT(1)
                    FROM LocalTransactions
                    WHERE BranchId = @BranchId;
                    """;
                cmd.Parameters.AddWithValue("@BranchId", branchId.Trim());
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        private SqliteConnection OpenConnection()
        {
            var conn = new SqliteConnection(_connectionString);
            conn.Open();
            return conn;
        }

        private static void ExecuteNonQuery(SqliteConnection conn, SqliteTransaction tx, string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        private static void UpsertProductInternal(SqliteConnection conn, SqliteTransaction tx, ProductDto p)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO LocalProducts (Sku, Name, Quantity, NameVersion, StockVersion, UpdatedAtUtc)
                VALUES (@Sku, @Name, @Quantity, @NameVersion, @StockVersion, @UpdatedAtUtc)
                ON CONFLICT(Sku) DO UPDATE SET
                    Name = excluded.Name,
                    Quantity = excluded.Quantity,
                    NameVersion = excluded.NameVersion,
                    StockVersion = excluded.StockVersion,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;
            cmd.Parameters.AddWithValue("@Sku", p.Sku);
            cmd.Parameters.AddWithValue("@Name", p.Name);
            cmd.Parameters.AddWithValue("@Quantity", p.Quantity);
            cmd.Parameters.AddWithValue("@NameVersion", p.NameVersion);
            cmd.Parameters.AddWithValue("@StockVersion", p.StockVersion);
            cmd.Parameters.AddWithValue("@UpdatedAtUtc", ToIso(p.UpdatedAtUtc));
            cmd.ExecuteNonQuery();
        }

        private static void UpsertTransactionInternal(SqliteConnection conn, SqliteTransaction tx, TransactionRecordDto r)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO LocalTransactions
                    (OperationId, BranchId, Sku, OperationType, QuantityDelta, NewName, Note, CreatedAtUtc, AppliedAtUtc)
                VALUES
                    (@OperationId, @BranchId, @Sku, @OperationType, @QuantityDelta, @NewName, @Note, @CreatedAtUtc, @AppliedAtUtc)
                ON CONFLICT(OperationId) DO NOTHING;
                """;
            cmd.Parameters.AddWithValue("@OperationId", r.OperationId);
            cmd.Parameters.AddWithValue("@BranchId", r.BranchId);
            cmd.Parameters.AddWithValue("@Sku", r.Sku);
            cmd.Parameters.AddWithValue("@OperationType", r.OperationType);
            cmd.Parameters.AddWithValue("@QuantityDelta", r.QuantityDelta);
            cmd.Parameters.AddWithValue("@NewName", (object?)r.NewName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Note", (object?)r.Note ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@CreatedAtUtc", ToIso(r.CreatedAtUtc));
            cmd.Parameters.AddWithValue("@AppliedAtUtc", ToIso(r.AppliedAtUtc));
            cmd.ExecuteNonQuery();
        }

        private static void UpsertConflictInternal(SqliteConnection conn, SqliteTransaction tx, ConflictDto c)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO LocalConflicts
                    (ConflictId, OperationId, BranchId, Sku, ClientProposedName, ServerCurrentName,
                     BaseNameVersion, ServerNameVersion, Status, Resolution, WinningName, ResolvedByBranchId,
                     DetectedAtUtc, ResolvedAtUtc)
                VALUES
                    (@ConflictId, @OperationId, @BranchId, @Sku, @ClientProposedName, @ServerCurrentName,
                     @BaseNameVersion, @ServerNameVersion, @Status, @Resolution, @WinningName, @ResolvedByBranchId,
                     @DetectedAtUtc, @ResolvedAtUtc)
                ON CONFLICT(ConflictId) DO UPDATE SET
                    Status = excluded.Status,
                    Resolution = excluded.Resolution,
                    WinningName = excluded.WinningName,
                    ResolvedByBranchId = excluded.ResolvedByBranchId,
                    ResolvedAtUtc = excluded.ResolvedAtUtc;
                """;
            cmd.Parameters.AddWithValue("@ConflictId", c.ConflictId);
            cmd.Parameters.AddWithValue("@OperationId", c.OperationId);
            cmd.Parameters.AddWithValue("@BranchId", c.BranchId);
            cmd.Parameters.AddWithValue("@Sku", c.Sku);
            cmd.Parameters.AddWithValue("@ClientProposedName", c.ClientProposedName);
            cmd.Parameters.AddWithValue("@ServerCurrentName", c.ServerCurrentName);
            cmd.Parameters.AddWithValue("@BaseNameVersion", c.BaseNameVersion);
            cmd.Parameters.AddWithValue("@ServerNameVersion", c.ServerNameVersion);
            cmd.Parameters.AddWithValue("@Status", c.Status);
            cmd.Parameters.AddWithValue("@Resolution", (object?)c.Resolution ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@WinningName", (object?)c.WinningName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ResolvedByBranchId", (object?)c.ResolvedByBranchId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@DetectedAtUtc", ToIso(c.DetectedAtUtc));
            cmd.Parameters.AddWithValue("@ResolvedAtUtc", c.ResolvedAtUtc is null ? DBNull.Value : ToIso(c.ResolvedAtUtc.Value));
            cmd.ExecuteNonQuery();
        }

        private static string ToIso(DateTime dt) =>
            (dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime())
            .ToString("O", CultureInfo.InvariantCulture);

        private static DateTime FromIso(string iso) =>
            DateTime.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }
}

using System.Data;
using Lab6.Server.Database;
using Lab6.Shared.DTOs;
using Microsoft.Data.SqlClient;

namespace Lab6.Server.Repositories
{
    public class InventoryRepository
    {
        public List<ProductDto> GetAllProducts()
        {
            const string sql = """
                SELECT Sku, Name, Quantity, NameVersion, StockVersion, UpdatedAtUtc
                FROM dbo.Products
                ORDER BY Sku;
                """;

            using SqlConnection conn = DatabaseConnection.GetConnection();
            conn.Open();
            using var cmd = new SqlCommand(sql, conn);
            using SqlDataReader reader = cmd.ExecuteReader();

            var products = new List<ProductDto>();
            while (reader.Read())
            {
                products.Add(ReadProduct(reader));
            }
            return products;
        }

        public ProductDto? GetProductBySku(string sku)
        {
            using SqlConnection conn = DatabaseConnection.GetConnection();
            conn.Open();
            return GetProductBySkuInternal(conn, null, sku, withLock: false);
        }

        public List<TransactionRecordDto> GetRecentTransactions(int limit = 200)
        {
            const string sql = """
                SELECT TOP (@Limit)
                    OperationId, BranchId, Sku, OperationType, QuantityDelta, NewName, Note, CreatedAtUtc, AppliedAtUtc
                FROM dbo.InventoryTransactions
                ORDER BY AppliedAtUtc DESC;
                """;

            using SqlConnection conn = DatabaseConnection.GetConnection();
            conn.Open();
            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.Add("@Limit", SqlDbType.Int).Value = limit;
            using SqlDataReader reader = cmd.ExecuteReader();

            var list = new List<TransactionRecordDto>();
            while (reader.Read())
            {
                list.Add(ReadTransaction(reader));
            }
            return list;
        }

        public int CountTransactionsByBranch(string branchId)
        {
            if (string.IsNullOrWhiteSpace(branchId))
            {
                return 0;
            }

            const string sql = """
                SELECT COUNT(1)
                FROM dbo.InventoryTransactions
                WHERE BranchId = @BranchId;
                """;

            using SqlConnection conn = DatabaseConnection.GetConnection();
            conn.Open();
            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.Add("@BranchId", SqlDbType.VarChar, 50).Value = branchId.Trim();
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        public List<ConflictDto> GetConflicts()
        {
            const string sql = """
                SELECT ConflictId, OperationId, BranchId, Sku,
                       ClientProposedName, ServerCurrentName, BaseNameVersion, ServerNameVersion,
                       Status, Resolution, WinningName, ResolvedByBranchId, DetectedAtUtc, ResolvedAtUtc
                FROM dbo.ConflictLogs
                ORDER BY DetectedAtUtc DESC;
                """;

            using SqlConnection conn = DatabaseConnection.GetConnection();
            conn.Open();
            using var cmd = new SqlCommand(sql, conn);
            using SqlDataReader reader = cmd.ExecuteReader();

            var list = new List<ConflictDto>();
            while (reader.Read())
            {
                list.Add(ReadConflict(reader));
            }
            return list;
        }

        /// <summary>
        /// Applies a single inventory operation atomically and idempotently.
        /// Stock adjustments use deltas (Quantity + @Delta) and renames validate BaseNameVersion to detect conflicts.
        /// </summary>
        public (SyncOperationResultDto Result, TransactionRecordDto? AppliedTransaction) ApplyOperation(
            InventoryOperationDto op)
        {
            if (op is null ||
                string.IsNullOrWhiteSpace(op.OperationId) ||
                string.IsNullOrWhiteSpace(op.BranchId) ||
                string.IsNullOrWhiteSpace(op.Sku) ||
                string.IsNullOrWhiteSpace(op.OperationType))
            {
                return (new SyncOperationResultDto
                {
                    OperationId = op?.OperationId ?? string.Empty,
                    Status = SyncResultStatus.Error,
                    Message = "Thao tác không hợp lệ (thiếu OperationId, BranchId, Sku hoặc OperationType)."
                }, null);
            }

            string opId = op.OperationId.Trim();
            string branchId = op.BranchId.Trim();
            string sku = op.Sku.Trim();
            string opType = op.OperationType.Trim().ToUpperInvariant();

            using SqlConnection conn = DatabaseConnection.GetConnection();
            conn.Open();
            using SqlTransaction tx = conn.BeginTransaction(IsolationLevel.Serializable);

            try
            {
                // 1. Idempotency check in InventoryTransactions
                if (TransactionExistsInternal(conn, tx, opId))
                {
                    ProductDto? current = GetProductBySkuInternal(conn, tx, sku, withLock: false);
                    tx.Commit();
                    return (new SyncOperationResultDto
                    {
                        OperationId = opId,
                        Status = SyncResultStatus.DuplicateIgnored,
                        Message = "Giao dịch đã được xử lý trước đó (bỏ qua trùng lặp).",
                        UpdatedProduct = current
                    }, null);
                }

                // 2. Idempotency check in ConflictLogs
                ConflictDto? existingConflict = GetConflictByOperationIdInternal(conn, tx, opId);
                if (existingConflict is not null)
                {
                    ProductDto? current = GetProductBySkuInternal(conn, tx, sku, withLock: false);
                    tx.Commit();
                    return (new SyncOperationResultDto
                    {
                        OperationId = opId,
                        Status = string.Equals(existingConflict.Status, "PENDING", StringComparison.OrdinalIgnoreCase)
                            ? SyncResultStatus.Conflict
                            : SyncResultStatus.DuplicateIgnored,
                        Message = "Xung đột cho thao tác này đã được ghi nhận trước đó.",
                        UpdatedProduct = current,
                        Conflict = existingConflict
                    }, null);
                }

                // 3. Lock target product row
                ProductDto? product = GetProductBySkuInternal(conn, tx, sku, withLock: true);
                if (product is null)
                {
                    tx.Rollback();
                    return (new SyncOperationResultDto
                    {
                        OperationId = opId,
                        Status = SyncResultStatus.Error,
                        Message = $"Không tìm thấy mặt hàng '{sku}'."
                    }, null);
                }

                DateTime now = DateTime.UtcNow;

                if (opType is OperationTypes.Import or OperationTypes.Export or OperationTypes.Adjust)
                {
                    if (op.QuantityDelta == 0)
                    {
                        tx.Rollback();
                        return (new SyncOperationResultDto
                        {
                            OperationId = opId,
                            Status = SyncResultStatus.Error,
                            Message = "QuantityDelta phải khác 0 đối với thao tác nhập/xuất/điều chỉnh."
                        }, null);
                    }

                    const string updateStockSql = """
                        UPDATE dbo.Products
                        SET Quantity = Quantity + @Delta,
                            StockVersion = StockVersion + 1,
                            UpdatedAtUtc = @UpdatedAtUtc
                        WHERE Sku = @Sku;
                        """;

                    using (var updateCmd = new SqlCommand(updateStockSql, conn, tx))
                    {
                        updateCmd.Parameters.Add("@Delta", SqlDbType.Int).Value = op.QuantityDelta;
                        updateCmd.Parameters.Add("@UpdatedAtUtc", SqlDbType.DateTime2).Value = now;
                        updateCmd.Parameters.Add("@Sku", SqlDbType.VarChar, 50).Value = sku;
                        updateCmd.ExecuteNonQuery();
                    }

                    var txRecord = new TransactionRecordDto
                    {
                        OperationId = opId,
                        BranchId = branchId,
                        Sku = sku,
                        OperationType = opType,
                        QuantityDelta = op.QuantityDelta,
                        NewName = null,
                        Note = op.Note,
                        CreatedAtUtc = op.CreatedAtUtc == default ? now : op.CreatedAtUtc,
                        AppliedAtUtc = now
                    };
                    InsertTransactionInternal(conn, tx, txRecord);

                    ProductDto updated = GetProductBySkuInternal(conn, tx, sku, withLock: false)!;
                    tx.Commit();

                    return (new SyncOperationResultDto
                    {
                        OperationId = opId,
                        Status = SyncResultStatus.Applied,
                        Message = $"Đã áp dụng delta {op.QuantityDelta:+#;-#;0} cho {sku}. Tồn mới: {updated.Quantity}.",
                        UpdatedProduct = updated
                    }, txRecord);
                }

                if (opType == OperationTypes.Rename)
                {
                    string proposedName = op.NewName?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(proposedName))
                    {
                        tx.Rollback();
                        return (new SyncOperationResultDto
                        {
                            OperationId = opId,
                            Status = SyncResultStatus.Error,
                            Message = "Tên mặt hàng mới không được để trống."
                        }, null);
                    }

                    // Same name already on Server -> record idempotently as applied
                    if (string.Equals(product.Name, proposedName, StringComparison.Ordinal))
                    {
                        var txRecord = new TransactionRecordDto
                        {
                            OperationId = opId,
                            BranchId = branchId,
                            Sku = sku,
                            OperationType = opType,
                            QuantityDelta = 0,
                            NewName = proposedName,
                            Note = op.Note,
                            CreatedAtUtc = op.CreatedAtUtc == default ? now : op.CreatedAtUtc,
                            AppliedAtUtc = now
                        };
                        InsertTransactionInternal(conn, tx, txRecord);
                        tx.Commit();

                        return (new SyncOperationResultDto
                        {
                            OperationId = opId,
                            Status = SyncResultStatus.Applied,
                            Message = $"Tên của {sku} đã khớp với '{proposedName}'.",
                            UpdatedProduct = product
                        }, txRecord);
                    }

                    // Concurrent rename conflict check: stale BaseNameVersion
                    if (op.BaseNameVersion != product.NameVersion)
                    {
                        var conflict = new ConflictDto
                        {
                            ConflictId = Guid.NewGuid().ToString("N"),
                            OperationId = opId,
                            BranchId = branchId,
                            Sku = sku,
                            ClientProposedName = proposedName,
                            ServerCurrentName = product.Name,
                            BaseNameVersion = op.BaseNameVersion,
                            ServerNameVersion = product.NameVersion,
                            Status = "PENDING",
                            DetectedAtUtc = now
                        };

                        InsertConflictInternal(conn, tx, conflict);
                        tx.Commit();

                        return (new SyncOperationResultDto
                        {
                            OperationId = opId,
                            Status = SyncResultStatus.Conflict,
                            Message = $"Phát hiện xung đột đổi tên cho {sku}: Server hiện là '{product.Name}' (v{product.NameVersion}), Client đề xuất '{proposedName}' (từ v{op.BaseNameVersion}).",
                            UpdatedProduct = product,
                            Conflict = conflict
                        }, null);
                    }

                    const string renameSql = """
                        UPDATE dbo.Products
                        SET Name = @NewName,
                            NameVersion = NameVersion + 1,
                            UpdatedAtUtc = @UpdatedAtUtc
                        WHERE Sku = @Sku;
                        """;

                    using (var renameCmd = new SqlCommand(renameSql, conn, tx))
                    {
                        renameCmd.Parameters.Add("@NewName", SqlDbType.NVarChar, 200).Value = proposedName;
                        renameCmd.Parameters.Add("@UpdatedAtUtc", SqlDbType.DateTime2).Value = now;
                        renameCmd.Parameters.Add("@Sku", SqlDbType.VarChar, 50).Value = sku;
                        renameCmd.ExecuteNonQuery();
                    }

                    var renameTx = new TransactionRecordDto
                    {
                        OperationId = opId,
                        BranchId = branchId,
                        Sku = sku,
                        OperationType = opType,
                        QuantityDelta = 0,
                        NewName = proposedName,
                        Note = op.Note,
                        CreatedAtUtc = op.CreatedAtUtc == default ? now : op.CreatedAtUtc,
                        AppliedAtUtc = now
                    };
                    InsertTransactionInternal(conn, tx, renameTx);

                    ProductDto renamedProduct = GetProductBySkuInternal(conn, tx, sku, withLock: false)!;
                    tx.Commit();

                    return (new SyncOperationResultDto
                    {
                        OperationId = opId,
                        Status = SyncResultStatus.Applied,
                        Message = $"Đã đổi tên {sku} thành '{proposedName}' (v{renamedProduct.NameVersion}).",
                        UpdatedProduct = renamedProduct
                    }, renameTx);
                }

                tx.Rollback();
                return (new SyncOperationResultDto
                {
                    OperationId = opId,
                    Status = SyncResultStatus.Error,
                    Message = $"Loại thao tác '{opType}' không được hỗ trợ."
                }, null);
            }
            catch (SqlException ex) when (ex.Number is 2627 or 2601)
            {
                TryRollback(tx);
                ProductDto? current = GetProductBySku(sku);
                return (new SyncOperationResultDto
                {
                    OperationId = opId,
                    Status = SyncResultStatus.DuplicateIgnored,
                    Message = "Giao dịch trùng lặp đã được bỏ qua an toàn.",
                    UpdatedProduct = current
                }, null);
            }
            catch
            {
                TryRollback(tx);
                throw;
            }
        }

        /// <summary>
        /// Resolves a logged rename conflict using the user's selected choice and records the resolution audit trail.
        /// </summary>
        public (ConflictResolveResponse Response, TransactionRecordDto? AuditTransaction) ResolveConflict(
            ConflictResolveRequest request)
        {
            if (request is null ||
                string.IsNullOrWhiteSpace(request.ConflictId) ||
                string.IsNullOrWhiteSpace(request.Choice))
            {
                return (new ConflictResolveResponse
                {
                    Success = false,
                    Message = "Thiếu ConflictId hoặc lựa chọn xử lý xung đột."
                }, null);
            }

            string choice = request.Choice.Trim().ToUpperInvariant();
            if (choice is not (ConflictChoices.KeepClient or ConflictChoices.KeepServer))
            {
                return (new ConflictResolveResponse
                {
                    Success = false,
                    Message = $"Lựa chọn '{choice}' không hợp lệ."
                }, null);
            }

            using SqlConnection conn = DatabaseConnection.GetConnection();
            conn.Open();
            using SqlTransaction tx = conn.BeginTransaction(IsolationLevel.Serializable);

            try
            {
                ConflictDto? conflict = GetConflictByIdInternal(conn, tx, request.ConflictId.Trim(), withLock: true);
                if (conflict is null)
                {
                    tx.Rollback();
                    return (new ConflictResolveResponse
                    {
                        Success = false,
                        Message = $"Không tìm thấy xung đột '{request.ConflictId}'."
                    }, null);
                }

                if (string.Equals(conflict.Status, "RESOLVED", StringComparison.OrdinalIgnoreCase))
                {
                    ProductDto? current = GetProductBySkuInternal(conn, tx, conflict.Sku, withLock: false);
                    tx.Commit();
                    return (new ConflictResolveResponse
                    {
                        Success = true,
                        Message = "Xung đột này đã được xử lý trước đó.",
                        UpdatedProduct = current,
                        ResolvedConflict = conflict
                    }, null);
                }

                ProductDto product = GetProductBySkuInternal(conn, tx, conflict.Sku, withLock: true)
                    ?? throw new InvalidOperationException($"Missing product '{conflict.Sku}' for conflict '{conflict.ConflictId}'.");

                DateTime now = DateTime.UtcNow;
                string resolvedBy = string.IsNullOrWhiteSpace(request.BranchId) ? conflict.BranchId : request.BranchId.Trim();
                string winningName;
                TransactionRecordDto? auditTx = null;

                if (choice == ConflictChoices.KeepClient)
                {
                    winningName = conflict.ClientProposedName;
                    const string updateProductSql = """
                        UPDATE dbo.Products
                        SET Name = @Name,
                            NameVersion = NameVersion + 1,
                            UpdatedAtUtc = @UpdatedAtUtc
                        WHERE Sku = @Sku;
                        """;

                    using var updateCmd = new SqlCommand(updateProductSql, conn, tx);
                    updateCmd.Parameters.Add("@Name", SqlDbType.NVarChar, 200).Value = winningName;
                    updateCmd.Parameters.Add("@UpdatedAtUtc", SqlDbType.DateTime2).Value = now;
                    updateCmd.Parameters.Add("@Sku", SqlDbType.VarChar, 50).Value = conflict.Sku;
                    updateCmd.ExecuteNonQuery();

                    auditTx = new TransactionRecordDto
                    {
                        OperationId = $"RESOLVE-{conflict.ConflictId}",
                        BranchId = resolvedBy,
                        Sku = conflict.Sku,
                        OperationType = OperationTypes.Rename,
                        QuantityDelta = 0,
                        NewName = winningName,
                        Note = $"Xu ly xung dot ({choice}): chon '{winningName}'",
                        CreatedAtUtc = now,
                        AppliedAtUtc = now
                    };
                    InsertTransactionInternal(conn, tx, auditTx);
                }
                else
                {
                    winningName = product.Name;
                }

                const string resolveConflictSql = """
                    UPDATE dbo.ConflictLogs
                    SET Status = 'RESOLVED',
                        Resolution = @Resolution,
                        WinningName = @WinningName,
                        ResolvedByBranchId = @ResolvedByBranchId,
                        ResolvedAtUtc = @ResolvedAtUtc
                    WHERE ConflictId = @ConflictId;
                    """;

                using (var resolveCmd = new SqlCommand(resolveConflictSql, conn, tx))
                {
                    resolveCmd.Parameters.Add("@Resolution", SqlDbType.VarChar, 30).Value = choice;
                    resolveCmd.Parameters.Add("@WinningName", SqlDbType.NVarChar, 200).Value = winningName;
                    resolveCmd.Parameters.Add("@ResolvedByBranchId", SqlDbType.VarChar, 50).Value = resolvedBy;
                    resolveCmd.Parameters.Add("@ResolvedAtUtc", SqlDbType.DateTime2).Value = now;
                    resolveCmd.Parameters.Add("@ConflictId", SqlDbType.VarChar, 64).Value = conflict.ConflictId;
                    resolveCmd.ExecuteNonQuery();
                }

                ProductDto updatedProduct = GetProductBySkuInternal(conn, tx, conflict.Sku, withLock: false)!;
                ConflictDto resolvedConflict = GetConflictByIdInternal(conn, tx, conflict.ConflictId, withLock: false)!;
                tx.Commit();

                return (new ConflictResolveResponse
                {
                    Success = true,
                    Message = $"Đã xử lý xung đột {conflict.Sku} theo lựa chọn {choice}: tên chính thức là '{winningName}'.",
                    UpdatedProduct = updatedProduct,
                    ResolvedConflict = resolvedConflict
                }, auditTx);
            }
            catch
            {
                TryRollback(tx);
                throw;
            }
        }

        private static bool TransactionExistsInternal(SqlConnection conn, SqlTransaction tx, string operationId)
        {
            const string sql = "SELECT COUNT(1) FROM dbo.InventoryTransactions WHERE OperationId = @OperationId;";
            using var cmd = new SqlCommand(sql, conn, tx);
            cmd.Parameters.Add("@OperationId", SqlDbType.VarChar, 64).Value = operationId;
            return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }

        private static ProductDto? GetProductBySkuInternal(
            SqlConnection conn,
            SqlTransaction? tx,
            string sku,
            bool withLock)
        {
            string lockHint = withLock ? "WITH (UPDLOCK, HOLDLOCK)" : string.Empty;
            string sql = $"""
                SELECT Sku, Name, Quantity, NameVersion, StockVersion, UpdatedAtUtc
                FROM dbo.Products {lockHint}
                WHERE Sku = @Sku;
                """;

            using var cmd = new SqlCommand(sql, conn, tx);
            cmd.Parameters.Add("@Sku", SqlDbType.VarChar, 50).Value = sku;
            using SqlDataReader reader = cmd.ExecuteReader();
            return reader.Read() ? ReadProduct(reader) : null;
        }

        private static ConflictDto? GetConflictByOperationIdInternal(
            SqlConnection conn,
            SqlTransaction tx,
            string operationId)
        {
            const string sql = """
                SELECT ConflictId, OperationId, BranchId, Sku,
                       ClientProposedName, ServerCurrentName, BaseNameVersion, ServerNameVersion,
                       Status, Resolution, WinningName, ResolvedByBranchId, DetectedAtUtc, ResolvedAtUtc
                FROM dbo.ConflictLogs
                WHERE OperationId = @OperationId;
                """;

            using var cmd = new SqlCommand(sql, conn, tx);
            cmd.Parameters.Add("@OperationId", SqlDbType.VarChar, 64).Value = operationId;
            using SqlDataReader reader = cmd.ExecuteReader();
            return reader.Read() ? ReadConflict(reader) : null;
        }

        private static ConflictDto? GetConflictByIdInternal(
            SqlConnection conn,
            SqlTransaction tx,
            string conflictId,
            bool withLock)
        {
            string lockHint = withLock ? "WITH (UPDLOCK, HOLDLOCK)" : string.Empty;
            string sql = $"""
                SELECT ConflictId, OperationId, BranchId, Sku,
                       ClientProposedName, ServerCurrentName, BaseNameVersion, ServerNameVersion,
                       Status, Resolution, WinningName, ResolvedByBranchId, DetectedAtUtc, ResolvedAtUtc
                FROM dbo.ConflictLogs {lockHint}
                WHERE ConflictId = @ConflictId;
                """;

            using var cmd = new SqlCommand(sql, conn, tx);
            cmd.Parameters.Add("@ConflictId", SqlDbType.VarChar, 64).Value = conflictId;
            using SqlDataReader reader = cmd.ExecuteReader();
            return reader.Read() ? ReadConflict(reader) : null;
        }

        private static void InsertTransactionInternal(SqlConnection conn, SqlTransaction tx, TransactionRecordDto record)
        {
            const string sql = """
                INSERT INTO dbo.InventoryTransactions
                    (OperationId, BranchId, Sku, OperationType, QuantityDelta, NewName, Note, CreatedAtUtc, AppliedAtUtc)
                VALUES
                    (@OperationId, @BranchId, @Sku, @OperationType, @QuantityDelta, @NewName, @Note, @CreatedAtUtc, @AppliedAtUtc);
                """;

            using var cmd = new SqlCommand(sql, conn, tx);
            cmd.Parameters.Add("@OperationId", SqlDbType.VarChar, 64).Value = record.OperationId;
            cmd.Parameters.Add("@BranchId", SqlDbType.VarChar, 50).Value = record.BranchId;
            cmd.Parameters.Add("@Sku", SqlDbType.VarChar, 50).Value = record.Sku;
            cmd.Parameters.Add("@OperationType", SqlDbType.VarChar, 30).Value = record.OperationType;
            cmd.Parameters.Add("@QuantityDelta", SqlDbType.Int).Value = record.QuantityDelta;
            cmd.Parameters.Add("@NewName", SqlDbType.NVarChar, 200).Value = (object?)record.NewName ?? DBNull.Value;
            cmd.Parameters.Add("@Note", SqlDbType.NVarChar, 250).Value = (object?)record.Note ?? DBNull.Value;
            cmd.Parameters.Add("@CreatedAtUtc", SqlDbType.DateTime2).Value = record.CreatedAtUtc;
            cmd.Parameters.Add("@AppliedAtUtc", SqlDbType.DateTime2).Value = record.AppliedAtUtc;
            cmd.ExecuteNonQuery();
        }

        private static void InsertConflictInternal(SqlConnection conn, SqlTransaction tx, ConflictDto conflict)
        {
            const string sql = """
                INSERT INTO dbo.ConflictLogs
                    (ConflictId, OperationId, BranchId, Sku, ClientProposedName, ServerCurrentName,
                     BaseNameVersion, ServerNameVersion, Status, DetectedAtUtc)
                VALUES
                    (@ConflictId, @OperationId, @BranchId, @Sku, @ClientProposedName, @ServerCurrentName,
                     @BaseNameVersion, @ServerNameVersion, @Status, @DetectedAtUtc);
                """;

            using var cmd = new SqlCommand(sql, conn, tx);
            cmd.Parameters.Add("@ConflictId", SqlDbType.VarChar, 64).Value = conflict.ConflictId;
            cmd.Parameters.Add("@OperationId", SqlDbType.VarChar, 64).Value = conflict.OperationId;
            cmd.Parameters.Add("@BranchId", SqlDbType.VarChar, 50).Value = conflict.BranchId;
            cmd.Parameters.Add("@Sku", SqlDbType.VarChar, 50).Value = conflict.Sku;
            cmd.Parameters.Add("@ClientProposedName", SqlDbType.NVarChar, 200).Value = conflict.ClientProposedName;
            cmd.Parameters.Add("@ServerCurrentName", SqlDbType.NVarChar, 200).Value = conflict.ServerCurrentName;
            cmd.Parameters.Add("@BaseNameVersion", SqlDbType.Int).Value = conflict.BaseNameVersion;
            cmd.Parameters.Add("@ServerNameVersion", SqlDbType.Int).Value = conflict.ServerNameVersion;
            cmd.Parameters.Add("@Status", SqlDbType.VarChar, 20).Value = conflict.Status;
            cmd.Parameters.Add("@DetectedAtUtc", SqlDbType.DateTime2).Value = conflict.DetectedAtUtc;
            cmd.ExecuteNonQuery();
        }

        private static ProductDto ReadProduct(SqlDataReader reader) => new()
        {
            Sku = reader.GetString(0),
            Name = reader.GetString(1),
            Quantity = reader.GetInt32(2),
            NameVersion = reader.GetInt32(3),
            StockVersion = reader.GetInt32(4),
            UpdatedAtUtc = DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc)
        };

        private static TransactionRecordDto ReadTransaction(SqlDataReader reader) => new()
        {
            OperationId = reader.GetString(0),
            BranchId = reader.GetString(1),
            Sku = reader.GetString(2),
            OperationType = reader.GetString(3),
            QuantityDelta = reader.GetInt32(4),
            NewName = reader.IsDBNull(5) ? null : reader.GetString(5),
            Note = reader.IsDBNull(6) ? null : reader.GetString(6),
            CreatedAtUtc = DateTime.SpecifyKind(reader.GetDateTime(7), DateTimeKind.Utc),
            AppliedAtUtc = DateTime.SpecifyKind(reader.GetDateTime(8), DateTimeKind.Utc)
        };

        private static ConflictDto ReadConflict(SqlDataReader reader) => new()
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
            DetectedAtUtc = DateTime.SpecifyKind(reader.GetDateTime(12), DateTimeKind.Utc),
            ResolvedAtUtc = reader.IsDBNull(13) ? null : DateTime.SpecifyKind(reader.GetDateTime(13), DateTimeKind.Utc)
        };

        private static void TryRollback(SqlTransaction tx)
        {
            try
            {
                tx.Rollback();
            }
            catch
            {
            }
        }
    }
}

using Client.Data;
using Client.Network;
using Lab6.Shared.DTOs;

namespace Client.Services
{
    /// <summary>
    /// Coordinates local SQLite persistence, durable disk Outbox flushing, heartbeat-based disconnect detection,
    /// automatic reconnection, and real-time Server push propagation.
    /// </summary>
    public class SyncManager : IDisposable
    {
        private readonly InventoryClient _client;
        private readonly SemaphoreSlim _syncLock = new(1, 1);
        private readonly string _dataDirectory;

        private CancellationTokenSource? _loopCts;
        private Task? _loopTask;
        private volatile bool _isOnline;
        private volatile bool _started;
        private volatile bool _manualOffline;
        private bool _disposed;

        public string ServerIp { get; private set; } = "127.0.0.1";
        public int ServerPort { get; private set; } = 5000;
        public string BranchId { get; private set; } = string.Empty;
        public string BranchName { get; private set; } = string.Empty;
        public LocalDatabase? LocalDb { get; private set; }

        public bool IsOnline => _isOnline;

        public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromMilliseconds(1500);
        public TimeSpan HeartbeatTimeout { get; set; } = TimeSpan.FromMilliseconds(2500);
        public TimeSpan ReconnectInterval { get; set; } = TimeSpan.FromSeconds(2);
        public int PerOperationSyncDelayMs { get; set; }

        public event Action<bool>? OnlineStatusChanged;
        public event Action? DataChanged;
        public event Action<ConflictDto>? ConflictDetected;
        public event Action<string>? LogMessage;

        public SyncManager(string? dataDirectory = null)
        {
            _dataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
                ? LocalDatabase.GetDefaultDataDirectory()
                : dataDirectory;

            _client = new InventoryClient(
                connectTimeout: TimeSpan.FromSeconds(3),
                requestTimeout: TimeSpan.FromSeconds(8));

            _client.ProductUpdatedReceived += OnServerProductUpdated;
            _client.ConnectionStatusChanged += OnClientConnectionStatusChanged;
        }

        public string DataDirectory => _dataDirectory;

        /// <summary>
        /// Opens the local SQLite database immediately without requiring network access (supports D7 offline recovery).
        /// </summary>
        public void InitializeOfflineState(string serverIp, int serverPort, string branchId, string branchName)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (string.IsNullOrWhiteSpace(branchId))
            {
                throw new ArgumentException("Mã chi nhánh không được để trống.", nameof(branchId));
            }

            ServerIp = serverIp.Trim();
            ServerPort = serverPort;
            BranchId = branchId.Trim();
            BranchName = string.IsNullOrWhiteSpace(branchName) ? BranchId : branchName.Trim();

            LocalDb = new LocalDatabase(BranchId, _dataDirectory);
            LocalDatabase.SaveSessionConfig(_dataDirectory, new ClientSessionConfig
            {
                ServerIp = ServerIp,
                ServerPort = ServerPort,
                BranchId = BranchId,
                BranchName = BranchName
            });

            DataChanged?.Invoke();
        }

        /// <summary>
        /// Starts synchronization for a branch: opens local SQLite, attempts initial connect + sync,
        /// and begins background heartbeat &amp; auto-reconnect loop.
        /// </summary>
        public async Task StartAsync(
            string serverIp,
            int serverPort,
            string branchId,
            string branchName,
            CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            await StopAsync().ConfigureAwait(false);

            InitializeOfflineState(serverIp, serverPort, branchId, branchName);
            _manualOffline = false;
            _started = true;

            await TryConnectAndSyncOnceAsync(cancellationToken).ConfigureAwait(false);

            _loopCts = new CancellationTokenSource();
            CancellationToken loopToken = _loopCts.Token;
            _loopTask = Task.Run(() => RunHeartbeatAndReconnectLoopAsync(loopToken), loopToken);
        }

        public async Task StopAsync()
        {
            _started = false;

            if (_loopCts is not null)
            {
                try { _loopCts.Cancel(); } catch { }
                if (_loopTask is not null)
                {
                    try { await _loopTask.ConfigureAwait(false); } catch { }
                }
                _loopCts.Dispose();
                _loopCts = null;
                _loopTask = null;
            }

            _client.Disconnect();
            SetOnline(false);
        }

        /// <summary>
        /// Simulates or manually triggers offline mode (disconnects TCP and pauses auto-reconnect until GoOnlineAsync).
        /// </summary>
        public void GoOffline()
        {
            _manualOffline = true;
            _client.Disconnect();
            SetOnline(false);
            Log("Đã chuyển sang chế độ NGOẠI TUYẾN (Offline). Mọi thao tác vẫn được lưu vào đĩa.");
        }

        /// <summary>
        /// Resumes online mode and immediately triggers reconnect + Outbox flush.
        /// </summary>
        public async Task GoOnlineAsync(CancellationToken cancellationToken = default)
        {
            _manualOffline = false;
            Log("Đang thử kết nối lại với Server...");
            await TryConnectAndSyncOnceAsync(cancellationToken).ConfigureAwait(false);
        }

        public async Task ImportStockAsync(string sku, int quantity, string? note = null)
        {
            if (quantity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(quantity), "Số lượng nhập phải lớn hơn 0.");
            }

            await EnqueueAndSyncOperationAsync(new InventoryOperationDto
            {
                OperationId = Guid.NewGuid().ToString("N"),
                BranchId = BranchId,
                Sku = sku.Trim(),
                OperationType = OperationTypes.Import,
                QuantityDelta = quantity,
                Note = string.IsNullOrWhiteSpace(note) ? $"Nhap {quantity}" : note.Trim(),
                CreatedAtUtc = DateTime.UtcNow
            }).ConfigureAwait(false);
        }

        public async Task ExportStockAsync(string sku, int quantity, string? note = null)
        {
            if (quantity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(quantity), "Số lượng bán/xuất phải lớn hơn 0.");
            }

            await EnqueueAndSyncOperationAsync(new InventoryOperationDto
            {
                OperationId = Guid.NewGuid().ToString("N"),
                BranchId = BranchId,
                Sku = sku.Trim(),
                OperationType = OperationTypes.Export,
                QuantityDelta = -quantity,
                Note = string.IsNullOrWhiteSpace(note) ? $"Xuat {quantity}" : note.Trim(),
                CreatedAtUtc = DateTime.UtcNow
            }).ConfigureAwait(false);
        }

        public async Task CreateMultipleExportsAsync(string sku, int voucherCount, int quantityPerVoucher = 1)
        {
            if (voucherCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(voucherCount), "Số phiếu phải lớn hơn 0.");
            }

            if (quantityPerVoucher <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(quantityPerVoucher), "Số lượng mỗi phiếu phải lớn hơn 0.");
            }

            LocalDatabase db = RequireLocalDb();
            string cleanSku = sku.Trim();

            for (int i = 1; i <= voucherCount; i++)
            {
                var op = new InventoryOperationDto
                {
                    OperationId = Guid.NewGuid().ToString("N"),
                    BranchId = BranchId,
                    Sku = cleanSku,
                    OperationType = OperationTypes.Export,
                    QuantityDelta = -quantityPerVoucher,
                    Note = $"Phieu xuat #{i}/{voucherCount} (-{quantityPerVoucher})",
                    CreatedAtUtc = DateTime.UtcNow
                };
                db.EnqueueOperation(op);
            }

            Log($"Đã lưu {voucherCount} phiếu xuất (-{quantityPerVoucher}/phiếu) cho {cleanSku} vào hàng chờ trên đĩa.");
            DataChanged?.Invoke();

            if (_isOnline && !_manualOffline)
            {
                await FlushOutboxAsync().ConfigureAwait(false);
            }
        }

        public async Task RenameProductAsync(string sku, string newName)
        {
            if (string.IsNullOrWhiteSpace(newName))
            {
                throw new ArgumentException("Tên mới không được để trống.", nameof(newName));
            }

            LocalDatabase db = RequireLocalDb();
            LocalProductView? current = db.GetEffectiveProduct(sku.Trim());
            int baseVersion = current?.NameVersion ?? 1;

            await EnqueueAndSyncOperationAsync(new InventoryOperationDto
            {
                OperationId = Guid.NewGuid().ToString("N"),
                BranchId = BranchId,
                Sku = sku.Trim(),
                OperationType = OperationTypes.Rename,
                QuantityDelta = 0,
                NewName = newName.Trim(),
                BaseNameVersion = baseVersion,
                Note = $"Doi ten -> '{newName.Trim()}' (base v{baseVersion})",
                CreatedAtUtc = DateTime.UtcNow
            }).ConfigureAwait(false);
        }

        public async Task<ConflictResolveResponse> ResolveConflictAsync(
            string conflictId,
            string choice,
            CancellationToken cancellationToken = default)
        {
            LocalDatabase db = RequireLocalDb();
            if (!_isOnline || !_client.IsConnected)
            {
                throw new InvalidOperationException("Cần kết nối Server (Online) để gửi quyết định xử lý xung đột.");
            }

            var request = new ConflictResolveRequest
            {
                ConflictId = conflictId,
                BranchId = BranchId,
                Choice = choice
            };

            ConflictResolveResponse response = await _client.ResolveConflictAsync(request, cancellationToken)
                .ConfigureAwait(false);

            if (response.Success)
            {
                db.MarkConflictResolved(response);
                Log(response.Message);
                DataChanged?.Invoke();
            }

            return response;
        }

        public async Task FlushOutboxAsync(CancellationToken cancellationToken = default)
        {
            LocalDatabase? db = LocalDb;
            if (db is null || _manualOffline)
            {
                return;
            }

            await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await FlushOutboxInternalAsync(db, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _syncLock.Release();
            }
        }

        public async Task ManualSyncAsync(CancellationToken cancellationToken = default)
        {
            if (_manualOffline)
            {
                _manualOffline = false;
            }

            await TryConnectAndSyncOnceAsync(cancellationToken).ConfigureAwait(false);
        }

        private async Task EnqueueAndSyncOperationAsync(InventoryOperationDto op)
        {
            LocalDatabase db = RequireLocalDb();
            db.EnqueueOperation(op);
            Log($"Đã lưu cục bộ [{op.OperationType}] {op.Sku} (delta={op.QuantityDelta:+#;-#;0}) vào Outbox.");
            DataChanged?.Invoke();

            if (_isOnline && !_manualOffline)
            {
                await FlushOutboxAsync().ConfigureAwait(false);
            }
        }

        private async Task TryConnectAndSyncOnceAsync(CancellationToken cancellationToken)
        {
            LocalDatabase? db = LocalDb;
            if (db is null || _manualOffline || _disposed)
            {
                return;
            }

            await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_manualOffline || _disposed)
                {
                    return;
                }

                if (!_client.IsConnected)
                {
                    await _client.ConnectAsync(ServerIp, ServerPort, cancellationToken).ConfigureAwait(false);
                    RegisterBranchResponse regResp = await _client.RegisterBranchAsync(BranchId, BranchName, cancellationToken)
                        .ConfigureAwait(false);

                    if (!regResp.Success)
                    {
                        Log($"Đăng ký chi nhánh thất bại: {regResp.Message}");
                        _client.Disconnect();
                        SetOnline(false);
                        return;
                    }

                    Log($"Kết nối & đăng ký thành công: {BranchId} ({regResp.Message})");
                }

                SetOnline(true);

                int syncedCount = await FlushOutboxInternalAsync(db, cancellationToken).ConfigureAwait(false);
                if (syncedCount == 0 || _client.IsConnected)
                {
                    SyncSnapshotResponse snapshot = await _client.PullSnapshotAsync(BranchId, cancellationToken)
                        .ConfigureAwait(false);
                    db.SaveSnapshot(snapshot);
                    DataChanged?.Invoke();
                    Log($"Đã đồng bộ Snapshot: {snapshot.Products.Count} SKU, {snapshot.Conflicts.Count} conflict.");
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _client.Disconnect();
                SetOnline(false);
                Log($"Không kết nối được Server ({ex.Message}) -> Đang chạy Ngoại tuyến (Offline).");
            }
            finally
            {
                _syncLock.Release();
            }
        }

        private async Task<int> FlushOutboxInternalAsync(LocalDatabase db, CancellationToken cancellationToken)
        {
            if (!_client.IsConnected || _manualOffline)
            {
                return 0;
            }

            List<InventoryOperationDto> pending = db.GetPendingOperations();
            if (pending.Count == 0)
            {
                return 0;
            }

            int syncedCount = 0;
            Log($"Bắt đầu đẩy {pending.Count} phiếu trong hàng chờ lên Server...");

            foreach (InventoryOperationDto op in pending)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (PerOperationSyncDelayMs > 0)
                {
                    await Task.Delay(PerOperationSyncDelayMs, cancellationToken).ConfigureAwait(false);
                }

                if (!_client.IsConnected || _manualOffline)
                {
                    break;
                }

                try
                {
                    SyncPushResultResponse pushResp = await _client.PushOperationsAsync(BranchId, [op], cancellationToken)
                        .ConfigureAwait(false);

                    foreach (SyncOperationResultDto res in pushResp.Results)
                    {
                        switch (res.Status)
                        {
                            case SyncResultStatus.Applied:
                            case SyncResultStatus.DuplicateIgnored:
                                db.MarkOperationSynced(res.OperationId, res.UpdatedProduct);
                                syncedCount++;
                                break;

                            case SyncResultStatus.Conflict:
                                if (res.Conflict is not null)
                                {
                                    db.MarkOperationConflict(res.OperationId, res.Conflict, res.UpdatedProduct);
                                    Log($"XUNG ĐỘT: {res.Message}");
                                    ConflictDetected?.Invoke(res.Conflict);
                                }
                                break;

                            default:
                                db.MarkOperationError(res.OperationId, res.Message);
                                Log($"Lỗi đồng bộ {res.OperationId}: {res.Message}");
                                break;
                        }
                    }

                    DataChanged?.Invoke();
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _client.Disconnect();
                    SetOnline(false);
                    Log($"Đứt mạng giữa lúc đồng bộ ({ex.Message}). Đã giữ nguyên các phiếu chưa gửi trong hàng chờ.");
                    break;
                }
            }

            if (syncedCount > 0 && _client.IsConnected)
            {
                try
                {
                    SyncSnapshotResponse snapshot = await _client.PullSnapshotAsync(BranchId, cancellationToken)
                        .ConfigureAwait(false);
                    db.SaveSnapshot(snapshot);
                    DataChanged?.Invoke();
                    Log($"Đồng bộ xong {syncedCount} phiếu.");
                }
                catch
                {
                    // Sẽ pull lại ở chu kỳ sau nếu rớt mạng ngay lúc cuối
                }
            }

            return syncedCount;
        }

        private async Task RunHeartbeatAndReconnectLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _started)
            {
                try
                {
                    TimeSpan waitDelay = _isOnline ? HeartbeatInterval : ReconnectInterval;
                    await Task.Delay(waitDelay, ct).ConfigureAwait(false);

                    if (_manualOffline)
                    {
                        continue;
                    }

                    if (_isOnline && _client.IsConnected)
                    {
                        try
                        {
                            await _client.SendHeartbeatAsync(BranchId, HeartbeatTimeout, ct).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested)
                        {
                            break;
                        }
                        catch (Exception ex)
                        {
                            _client.Disconnect();
                            SetOnline(false);
                            Log($"Mất kết nối Server (Heartbeat thất bại: {ex.Message}).");
                        }
                    }
                    else
                    {
                        await TryConnectAndSyncOnceAsync(ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                }
            }
        }

        private void OnServerProductUpdated(ProductUpdatedNotification notification)
        {
            LocalDatabase? db = LocalDb;
            if (db is null)
            {
                return;
            }

            db.ApplyServerProductUpdate(notification);
            Log($"[Cập nhật từ {notification.SourceBranchId}] {notification.Product.Sku}: " +
                $"'{notification.Product.Name}', Tồn = {notification.Product.Quantity}");
            DataChanged?.Invoke();
        }

        private void OnClientConnectionStatusChanged(bool connected)
        {
            if (!connected)
            {
                SetOnline(false);
            }
        }

        private void SetOnline(bool online)
        {
            if (_isOnline == online)
            {
                return;
            }

            _isOnline = online;
            OnlineStatusChanged?.Invoke(online);
        }

        private LocalDatabase RequireLocalDb() =>
            LocalDb ?? throw new InvalidOperationException("Chưa khởi tạo chi nhánh (LocalDatabase chưa mở).");

        private void Log(string message) => LogMessage?.Invoke(message);

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _started = false;

            if (_loopCts is not null)
            {
                try { _loopCts.Cancel(); } catch { }
                try { _loopCts.Dispose(); } catch { }
                _loopCts = null;
            }

            _client.ProductUpdatedReceived -= OnServerProductUpdated;
            _client.ConnectionStatusChanged -= OnClientConnectionStatusChanged;
            _client.Dispose();
            _syncLock.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}

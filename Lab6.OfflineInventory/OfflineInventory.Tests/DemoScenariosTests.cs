using Client.Data;
using Client.Services;
using Lab6.Server.Database;
using Lab6.Server.Repositories;
using Lab6.Server.Services;
using Lab6.Shared.DTOs;
using Microsoft.Data.SqlClient;
using Server.Network;

namespace OfflineInventory.Tests;

[CollectionDefinition("DemoScenarios", DisableParallelization = true)]
public class DemoScenariosCollection { }

[Collection("DemoScenarios")]
public class DemoScenariosTests : IAsyncLifetime
{
    private const string TestConnectionString =
        @"Server=(localdb)\MSSQLLocalDB;Database=OfflineInventoryDB_Tests;Trusted_Connection=True;TrustServerCertificate=True;";

    private readonly List<string> _tempDirs = [];
    private TcpServer? _server;
    private CancellationTokenSource? _serverCts;
    private Task? _serverTask;
    private int _port;

    public async Task InitializeAsync()
    {
        DatabaseConnection.ConfigureConnectionString(TestConnectionString);
        DatabaseConnection.EnsureDatabaseAndSchema();
        ResetTestDatabase();

        var branchService = new BranchRegistrationService();
        var syncService = new SyncService();
        _server = new TcpServer(0, branchService, syncService);
        _serverCts = new CancellationTokenSource();
        _serverTask = Task.Run(() => _server.StartAsync(_serverCts.Token));

        await WaitUntilAsync(() => _server.BoundPort > 0, TimeSpan.FromSeconds(5));
        _port = _server.BoundPort;
    }

    public async Task DisposeAsync()
    {
        if (_server is not null)
        {
            _server.Stop();
        }

        if (_serverCts is not null)
        {
            try { _serverCts.Cancel(); } catch { }
            _serverCts.Dispose();
        }

        if (_serverTask is not null)
        {
            try { await _serverTask; } catch { }
        }

        foreach (string dir in _tempDirs)
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            catch
            {
            }
        }
    }

    [Fact]
    public async Task D1_BasicPropagation_ClientBReceivesUpdateWithin2Seconds()
    {
        using var clientA = CreateSyncManager();
        using var clientB = CreateSyncManager();

        await clientA.StartAsync("127.0.0.1", _port, "CN-A", "Chi nhánh A");
        await clientB.StartAsync("127.0.0.1", _port, "CN-B", "Chi nhánh B");

        Assert.True(clientA.IsOnline);
        Assert.True(clientB.IsOnline);
        Assert.Equal(50, clientA.LocalDb!.GetEffectiveProduct("SKU-100")!.EffectiveQuantity);
        Assert.Equal(50, clientB.LocalDb!.GetEffectiveProduct("SKU-100")!.EffectiveQuantity);

        await clientA.ExportStockAsync("SKU-100", 5, "D1 ban 5 cai");

        bool bUpdated = await WaitUntilAsync(
            () => clientB.LocalDb!.GetEffectiveProduct("SKU-100")?.EffectiveQuantity == 45,
            TimeSpan.FromSeconds(2));

        Assert.True(bUpdated);
        Assert.True(clientA.IsOnline);
        Assert.True(clientB.IsOnline);
    }

    [Fact]
    public async Task D2_NetworkDisconnect_DetectedWithin5Seconds_AllowsOfflineEdits_B_Unaffected()
    {
        using var clientA = CreateSyncManager();
        using var clientB = CreateSyncManager();

        await clientA.StartAsync("127.0.0.1", _port, "CN-A", "Chi nhánh A");
        await clientB.StartAsync("127.0.0.1", _port, "CN-B", "Chi nhánh B");

        // Simulate abrupt network drop for A while B remains online
        clientA.GoOffline();
        // Also ensure heartbeat detection works when server kills A's socket unexpectedly:
        await clientA.GoOnlineAsync();
        await WaitUntilAsync(() => clientA.IsOnline, TimeSpan.FromSeconds(3));

        // Force-close A's socket on the server side to mimic abrupt TCP disconnect
        _server!.DisconnectBranchSessions("CN-A");

        bool aDetectedOffline = await WaitUntilAsync(() => !clientA.IsOnline, TimeSpan.FromSeconds(5));
        Assert.True(aDetectedOffline);
        Assert.True(clientB.IsOnline);

        // Stop auto-reconnect temporarily so A stays offline during local edits
        clientA.GoOffline();
        await clientA.ExportStockAsync("SKU-100", 2, "A ban khi mat mang");

        Assert.Equal(48, clientA.LocalDb!.GetEffectiveProduct("SKU-100")!.EffectiveQuantity);
        Assert.Equal(1, clientA.LocalDb!.GetOutboxCounts().Pending);
        Assert.True(clientB.IsOnline);
        Assert.Equal(50, clientB.LocalDb!.GetEffectiveProduct("SKU-100")!.EffectiveQuantity);
    }

    [Fact]
    public async Task D3_ConcurrentStockDeduction_FinalQuantityIs37()
    {
        using var clientA = CreateSyncManager();
        using var clientB = CreateSyncManager();

        await clientA.StartAsync("127.0.0.1", _port, "CN-A", "Chi nhánh A");
        await clientB.StartAsync("127.0.0.1", _port, "CN-B", "Chi nhánh B");

        // Precondition: SKU-100 starts at 50 -> A sells 5 (45) so both start at 45
        await clientA.ExportStockAsync("SKU-100", 5);
        await WaitUntilAsync(() => clientB.LocalDb!.GetEffectiveProduct("SKU-100")?.EffectiveQuantity == 45, TimeSpan.FromSeconds(2));

        // A goes offline and sells 5; B stays online and sells 3
        clientA.GoOffline();
        await clientA.ExportStockAsync("SKU-100", 5, "A offline ban 5");
        await clientB.ExportStockAsync("SKU-100", 3, "B online ban 3");

        Assert.Equal(40, clientA.LocalDb!.GetEffectiveProduct("SKU-100")!.EffectiveQuantity);
        Assert.Equal(42, clientB.LocalDb!.GetEffectiveProduct("SKU-100")!.EffectiveQuantity);

        // Reconnect A and wait for sync
        await clientA.GoOnlineAsync();

        bool converged = await WaitUntilAsync(
            () => clientA.LocalDb!.GetEffectiveProduct("SKU-100")?.EffectiveQuantity == 37
               && clientB.LocalDb!.GetEffectiveProduct("SKU-100")?.EffectiveQuantity == 37,
            TimeSpan.FromSeconds(5));

        Assert.True(converged);
        var repo = new InventoryRepository();
        Assert.Equal(37, repo.GetProductBySku("SKU-100")!.Quantity);
    }

    [Fact]
    public async Task D4_ConcurrentRename_DetectsConflict_ResolvesAndLogsAuditTrail()
    {
        using var clientA = CreateSyncManager();
        using var clientB = CreateSyncManager();

        await clientA.StartAsync("127.0.0.1", _port, "CN-A", "Chi nhánh A");
        await clientB.StartAsync("127.0.0.1", _port, "CN-B", "Chi nhánh B");

        ConflictDto? detectedOnA = null;
        clientA.ConflictDetected += c => detectedOnA = c;

        // A disconnects; A renames offline, B renames online
        clientA.GoOffline();
        await clientA.RenameProductAsync("SKU-100", "But bi xanh");
        await clientB.RenameProductAsync("SKU-100", "But bi xanh Thien Long");

        var repo = new InventoryRepository();
        Assert.Equal("But bi xanh Thien Long", repo.GetProductBySku("SKU-100")!.Name);

        // A reconnects -> must detect conflict and NOT silently overwrite
        await clientA.GoOnlineAsync();

        bool conflictDetected = await WaitUntilAsync(() => detectedOnA is not null, TimeSpan.FromSeconds(5));
        Assert.True(conflictDetected);
        Assert.Equal("PENDING", detectedOnA!.Status);
        Assert.Equal("But bi xanh", detectedOnA.ClientProposedName);
        Assert.Equal("But bi xanh Thien Long", detectedOnA.ServerCurrentName);

        // Server was not silently overwritten
        Assert.Equal("But bi xanh Thien Long", repo.GetProductBySku("SKU-100")!.Name);

        // User chooses KeepClient -> Server updates, logs resolution, and broadcasts to B
        ConflictResolveResponse resolveResp = await clientA.ResolveConflictAsync(detectedOnA.ConflictId, ConflictChoices.KeepClient);
        Assert.True(resolveResp.Success);
        Assert.Equal("But bi xanh", repo.GetProductBySku("SKU-100")!.Name);

        bool bSynced = await WaitUntilAsync(
            () => clientB.LocalDb!.GetEffectiveProduct("SKU-100")?.EffectiveName == "But bi xanh",
            TimeSpan.FromSeconds(3));
        Assert.True(bSynced);

        ConflictDto? loggedConflict = repo.GetConflicts().FirstOrDefault(c => c.ConflictId == detectedOnA.ConflictId);
        Assert.NotNull(loggedConflict);
        Assert.Equal("RESOLVED", loggedConflict.Status);
        Assert.Equal(ConflictChoices.KeepClient, loggedConflict.Resolution);
        Assert.Equal("But bi xanh", loggedConflict.WinningName);
    }

    [Fact]
    public async Task D5_MidSyncDisconnects_20ExportVouchers_ExactCountNoDuplicates()
    {
        using var clientA = CreateSyncManager();
        clientA.PerOperationSyncDelayMs = 40;

        await clientA.StartAsync("127.0.0.1", _port, "CN-A", "Chi nhánh A");
        clientA.GoOffline();

        await clientA.CreateMultipleExportsAsync("SKU-100", 20, 1);
        Assert.Equal(20, clientA.LocalDb!.GetOutboxCounts().Pending);

        // 3 disconnect-reconnect cycles mid-sync
        for (int cycle = 0; cycle < 3; cycle++)
        {
            Task syncTask = clientA.GoOnlineAsync();
            await Task.Delay(120);
            _server!.DisconnectBranchSessions("CN-A");
            clientA.GoOffline();
            try { await syncTask; } catch { }
        }

        // Final reconnect to finish flushing remaining operations
        clientA.PerOperationSyncDelayMs = 0;
        await clientA.GoOnlineAsync();

        bool allSynced = await WaitUntilAsync(
            () => clientA.LocalDb!.GetOutboxCounts().Pending == 0,
            TimeSpan.FromSeconds(8));

        Assert.True(allSynced);

        var repo = new InventoryRepository();
        Assert.Equal(20, repo.CountTransactionsByBranch("CN-A"));
        Assert.Equal(20, clientA.LocalDb!.GetBranchSyncedTransactionCount("CN-A"));
        Assert.Equal(30, repo.GetProductBySku("SKU-100")!.Quantity);
        Assert.Equal(30, clientA.LocalDb!.GetEffectiveProduct("SKU-100")!.EffectiveQuantity);
    }

    [Fact]
    public async Task D6_FreshClientC_LoadsFullSnapshot_WhileABContinueWorking()
    {
        using var clientA = CreateSyncManager();
        using var clientB = CreateSyncManager();

        await clientA.StartAsync("127.0.0.1", _port, "CN-A", "Chi nhánh A");
        await clientB.StartAsync("127.0.0.1", _port, "CN-B", "Chi nhánh B");

        await clientA.ExportStockAsync("SKU-100", 5);
        await WaitUntilAsync(() => clientB.LocalDb!.GetEffectiveProduct("SKU-100")?.EffectiveQuantity == 45, TimeSpan.FromSeconds(2));

        // Fresh Client C with completely empty local directory
        using var clientC = CreateSyncManager();
        Task cStartTask = clientC.StartAsync("127.0.0.1", _port, "CN-C", "Chi nhánh C");

        // While C connects & loads snapshot, A and B continue operating normally
        await clientB.ExportStockAsync("SKU-101", 10);
        await cStartTask;

        bool allConverged = await WaitUntilAsync(
            () => clientC.LocalDb!.GetEffectiveProduct("SKU-100")?.EffectiveQuantity == 45
               && clientC.LocalDb!.GetEffectiveProduct("SKU-101")?.EffectiveQuantity == 90
               && clientA.LocalDb!.GetEffectiveProduct("SKU-101")?.EffectiveQuantity == 90,
            TimeSpan.FromSeconds(4));

        Assert.True(allConverged);
        Assert.True(clientA.IsOnline);
        Assert.True(clientB.IsOnline);
        Assert.True(clientC.IsOnline);
    }

    [Fact]
    public async Task D7_ProcessRestartWithPendingOutbox_PersistsOnDiskAndSyncs()
    {
        string persistentDir = CreateTempDir();

        // First "process" instance: offline, creates 5 vouchers, then abruptly disposed (Task Manager kill simulation)
        using (var firstRun = CreateSyncManager(persistentDir))
        {
            await firstRun.StartAsync("127.0.0.1", _port, "CN-A", "Chi nhánh A");
            firstRun.GoOffline();
            await firstRun.CreateMultipleExportsAsync("SKU-100", 5, 1);

            Assert.Equal(5, firstRun.LocalDb!.GetOutboxCounts().Pending);
            Assert.Equal(45, firstRun.LocalDb!.GetEffectiveProduct("SKU-100")!.EffectiveQuantity);
        }

        // Verify disk DB directly before reconnecting
        var diskCheckDb = new LocalDatabase("CN-A", persistentDir);
        Assert.Equal(5, diskCheckDb.GetOutboxCounts().Pending);

        // Second "process" instance on the same directory: recovers pending outbox and syncs when online
        ClientSessionConfig? recoveredConfig = LocalDatabase.LoadSessionConfig(persistentDir);
        Assert.NotNull(recoveredConfig);
        Assert.Equal("CN-A", recoveredConfig.BranchId);

        using var secondRun = CreateSyncManager(persistentDir);
        await secondRun.StartAsync(
            recoveredConfig.ServerIp,
            recoveredConfig.ServerPort,
            recoveredConfig.BranchId,
            recoveredConfig.BranchName);

        bool flushed = await WaitUntilAsync(
            () => secondRun.LocalDb!.GetOutboxCounts().Pending == 0
               && secondRun.LocalDb!.GetOutboxCounts().Synced == 5,
            TimeSpan.FromSeconds(5));

        Assert.True(flushed);

        var repo = new InventoryRepository();
        Assert.Equal(5, repo.CountTransactionsByBranch("CN-A"));
        Assert.Equal(45, repo.GetProductBySku("SKU-100")!.Quantity);
    }

    private SyncManager CreateSyncManager(string? existingDir = null)
    {
        string dir = existingDir ?? CreateTempDir();
        return new SyncManager(dir)
        {
            HeartbeatInterval = TimeSpan.FromMilliseconds(400),
            HeartbeatTimeout = TimeSpan.FromMilliseconds(800),
            ReconnectInterval = TimeSpan.FromMilliseconds(400)
        };
    }

    private string CreateTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"lab6_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private static void ResetTestDatabase()
    {
        using var conn = new SqlConnection(TestConnectionString);
        conn.Open();
        const string sql = """
            DELETE FROM dbo.ConflictLogs;
            DELETE FROM dbo.InventoryTransactions;
            DELETE FROM dbo.Branches;
            DELETE FROM dbo.Products;

            INSERT INTO dbo.Products (Sku, Name, Quantity, NameVersion, StockVersion, UpdatedAtUtc)
            VALUES
                ('SKU-100', N'But bi', 50, 1, 1, SYSUTCDATETIME()),
                ('SKU-101', N'Vo 200 trang', 100, 1, 1, SYSUTCDATETIME()),
                ('SKU-102', N'Thuoc ke 30cm', 80, 1, 1, SYSUTCDATETIME()),
                ('SKU-103', N'Tay chi', 120, 1, 1, SYSUTCDATETIME());
            """;
        using var cmd = new SqlCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(30);
        }

        return condition();
    }
}

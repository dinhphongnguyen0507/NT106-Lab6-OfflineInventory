using System.Text;
using Lab6.Server.Database;
using Lab6.Server.Services;
using Server.Network;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

int port = 5000;
if (args.Length > 0 && int.TryParse(args[0], out int parsedPort) && parsedPort is >= 1 and <= 65535)
{
    port = parsedPort;
}

try
{
    Console.WriteLine("Đang kiểm tra / khởi tạo SQL Server Database & Schema...");
    DatabaseConnection.EnsureDatabaseAndSchema();
    Console.WriteLine("Database OfflineInventoryDB đã sẵn sàng.");

    var branchService = new BranchRegistrationService();
    var syncService = new SyncService();
    var server = new TcpServer(port, branchService, syncService);

    using var cts = new CancellationTokenSource();

    Console.CancelKeyPress += (sender, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
        server.Stop();
    };

    await server.StartAsync(cts.Token);
}
catch (Exception ex)
{
    Console.WriteLine($"[LỖI SERVER]: {ex.Message}");
}

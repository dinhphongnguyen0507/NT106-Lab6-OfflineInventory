using System.Text;
using Server.Database;
using Server.Network;
using Server.Repositories;
using Server.Services;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

try
{
    // Khởi tạo tầng Database & Service của Phong (TV3)
    var dbConnection = new DatabaseConnection(); // chờ Phong
    var branchRepo = new BranchRepository(dbConnection);
    var branchService = new BranchRegistrationService(branchRepo);

    var server = new TcpServer(port: 5000, branchService);

    Console.CancelKeyPress += (sender, e) =>
    {
        e.Cancel = true;
        server.Stop();
    };

    await server.StartAsync();
}
catch (Exception ex)
{
    Console.WriteLine($"[LỖI KHỞI ĐỘNG SERVER]: {ex.Message}");
    Console.ReadLine();
}
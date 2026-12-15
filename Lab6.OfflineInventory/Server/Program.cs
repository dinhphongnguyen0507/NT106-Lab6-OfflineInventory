using System.Text;
using Lab6.Server.Services;
using Server.Network;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

try
{
    // Khởi tạo trực tiếp Service của Phong (TV3)
    var branchService = new BranchRegistrationService();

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
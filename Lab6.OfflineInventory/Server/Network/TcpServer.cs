using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Server.Services;

namespace Server.Network
{
    public class TcpServer
    {
        private readonly int _port;
        private readonly TcpListener _listener;
        private readonly BranchRegistrationService _branchService;
        private readonly ConcurrentDictionary<string, ClientSession> _sessions = new();
        private CancellationTokenSource? _cts;

        public TcpServer(int port, BranchRegistrationService branchService)
        {
            _port = port;
            _branchService = branchService;
            // Lắng nghe trên tất cả card mạng để các máy Client khác trong LAN kết nối vào được
            _listener = new TcpListener(IPAddress.Any, _port);
        }

        public async Task StartAsync(CancellationToken externalToken = default)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            _listener.Start();

            Console.WriteLine("=================================================");
            Console.WriteLine($" TCP SERVER ĐANG CHẠY TẠI PORT {_port}");
            Console.WriteLine(" Nhấn Ctrl + C để dừng Server an toàn.");
            Console.WriteLine("=================================================");

            try
            {
                while (!_cts.Token.IsCancellationRequested)
                {
                    TcpClient tcpClient = await _listener.AcceptTcpClientAsync(_cts.Token);

                    var session = new ClientSession(tcpClient, _branchService, RemoveSession);
                    _sessions.TryAdd(session.SessionId, session);

                    // Mỗi Client được xử lý trên một Task độc lập
                    _ = Task.Run(() => session.ProcessAsync(_cts.Token), _cts.Token);
                }
            }
            catch (OperationCanceledException)
            {
                // Dừng Server theo yêu cầu
            }
            catch (SocketException) when (_cts.Token.IsCancellationRequested)
            {
                // Listener đã đóng chủ động
            }
        }

        private void RemoveSession(string sessionId)
        {
            _sessions.TryRemove(sessionId, out _);
        }

        public void Stop()
        {
            if (_cts == null || _cts.IsCancellationRequested) return;

            Console.WriteLine("\n[!] Đang đóng các phiên kết nối và tắt Server...");
            _cts.Cancel();
            _listener.Stop();

            foreach (var session in _sessions.Values)
            {
                session.Close();
            }
            _sessions.Clear();
            Console.WriteLine("[!] Server đã dừng an toàn.");
        }
    }
}
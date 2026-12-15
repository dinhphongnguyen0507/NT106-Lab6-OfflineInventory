using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Lab6.Server.Services;
using Lab6.Shared.DTOs;
using Lab6.Shared.Protocol;

namespace Server.Network
{
    public class TcpServer
    {
        private readonly int _port;
        private readonly TcpListener _listener;
        private readonly BranchRegistrationService _branchService;
        private readonly SyncService _syncService;
        private readonly ConcurrentDictionary<string, ClientSession> _sessions = new();
        private CancellationTokenSource? _cts;

        public int BoundPort { get; private set; }
        public int ActiveSessionCount => _sessions.Count;

        public TcpServer(int port, BranchRegistrationService branchService)
            : this(port, branchService, new SyncService())
        {
        }

        public TcpServer(int port, BranchRegistrationService branchService, SyncService syncService)
        {
            _port = port;
            _branchService = branchService;
            _syncService = syncService;
            // Lắng nghe trên tất cả card mạng để các máy Client khác trong LAN kết nối vào được
            _listener = new TcpListener(IPAddress.Any, _port);
        }

        public async Task StartAsync(CancellationToken externalToken = default)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            _listener.Start();
            BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;

            Console.WriteLine("=================================================");
            Console.WriteLine($" TCP SERVER ĐANG CHẠY TẠI PORT {BoundPort}");
            Console.WriteLine(" Nhấn Ctrl + C để dừng Server an toàn.");
            Console.WriteLine("=================================================");

            try
            {
                while (!_cts.Token.IsCancellationRequested)
                {
                    TcpClient tcpClient = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);

                    var session = new ClientSession(
                        tcpClient,
                        _branchService,
                        _syncService,
                        BroadcastAsync,
                        RemoveSession);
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

        /// <summary>
        /// Broadcasts a product update notification to all connected client sessions (optionally excluding the sender).
        /// </summary>
        public async Task BroadcastAsync(
            ProductUpdatedNotification notification,
            string? excludeSessionId = null,
            CancellationToken cancellationToken = default)
        {
            MessageEnvelope envelope = MessageEnvelope.Create(MessageTypes.ProductUpdated, notification);
            List<Task> tasks = [];

            foreach (KeyValuePair<string, ClientSession> kvp in _sessions)
            {
                if (excludeSessionId is not null && string.Equals(kvp.Key, excludeSessionId, StringComparison.Ordinal))
                {
                    continue;
                }

                ClientSession session = kvp.Value;
                tasks.Add(SendBroadcastSafeAsync(session, envelope, cancellationToken));
            }

            if (tasks.Count > 0)
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Forcefully disconnects all active sessions belonging to a branch (used for network-drop testing).
        /// </summary>
        public void DisconnectBranchSessions(string branchId)
        {
            foreach (ClientSession session in _sessions.Values)
            {
                if (string.Equals(session.BranchId, branchId, StringComparison.OrdinalIgnoreCase))
                {
                    session.Close();
                }
            }
        }

        private static async Task SendBroadcastSafeAsync(
            ClientSession session,
            MessageEnvelope envelope,
            CancellationToken cancellationToken)
        {
            try
            {
                await session.SendEnvelopeAsync(envelope, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Một client mất mạng không được làm ảnh hưởng các client khác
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

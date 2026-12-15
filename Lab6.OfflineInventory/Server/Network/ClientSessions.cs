using System.Net.Sockets;
using Lab6.Server.Services;
using Lab6.Shared.DTOs;
using Lab6.Shared.Protocol;

namespace Server.Network
{
    public class ClientSession
    {
        public string SessionId { get; } = Guid.NewGuid().ToString("N")[..8];
        public string? BranchId { get; private set; }
        public string RemoteEndPoint { get; }

        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly BranchRegistrationService _branchService;
        private readonly SyncService _syncService;
        private readonly Func<ProductUpdatedNotification, string?, CancellationToken, Task> _broadcastAsync;
        private readonly Action<string> _onDisconnected;
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        public ClientSession(
            TcpClient client,
            BranchRegistrationService branchService,
            SyncService syncService,
            Func<ProductUpdatedNotification, string?, CancellationToken, Task> broadcastAsync,
            Action<string> onDisconnected)
        {
            _client = client;
            _stream = client.GetStream();
            _branchService = branchService;
            _syncService = syncService;
            _broadcastAsync = broadcastAsync;
            _onDisconnected = onDisconnected;
            RemoteEndPoint = client.Client.RemoteEndPoint?.ToString() ?? "Unknown";
        }

        public async Task ProcessAsync(CancellationToken ct)
        {
            Console.WriteLine($"[+] Client kết nối | Session: {SessionId} | IP: {RemoteEndPoint}");

            try
            {
                while (!ct.IsCancellationRequested && _client.Connected)
                {
                    MessageEnvelope? envelope = await PacketHelper.ReceiveAsync(_stream, ct).ConfigureAwait(false);

                    // ReceiveAsync trả về null khi Client chủ động đóng kết nối
                    if (envelope == null)
                        break;

                    await HandleEnvelopeAsync(envelope, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Server đang dừng an toàn
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException or SocketException)
            {
                Console.WriteLine($"[!] Mất kết nối đột ngột | Session: {SessionId} | Chi nhánh: {BranchId ?? RemoteEndPoint}");
            }
            catch (InvalidDataException ex)
            {
                Console.WriteLine($"[!] Gói tin sai định dạng từ Session {SessionId}: {ex.Message}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Lỗi Session {SessionId}]: {ex.Message}");
            }
            finally
            {
                Close();
                _onDisconnected(SessionId);
                Console.WriteLine($"[-] Client ngắt kết nối | Session: {SessionId} | Chi nhánh: {BranchId ?? "Chưa đăng ký"}");
            }
        }

        public async Task SendEnvelopeAsync(MessageEnvelope envelope, CancellationToken ct)
        {
            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await PacketHelper.SendAsync(_stream, envelope, ct).ConfigureAwait(false);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private async Task HandleEnvelopeAsync(MessageEnvelope envelope, CancellationToken ct)
        {
            switch (envelope.Type)
            {
                case MessageTypes.RegisterBranch:
                    await HandleRegisterBranchAsync(envelope, ct).ConfigureAwait(false);
                    break;

                case MessageTypes.Heartbeat:
                    await HandleHeartbeatAsync(envelope, ct).ConfigureAwait(false);
                    break;

                case MessageTypes.SyncPull:
                    await HandleSyncPullAsync(envelope, ct).ConfigureAwait(false);
                    break;

                case MessageTypes.SyncPush:
                    await HandleSyncPushAsync(envelope, ct).ConfigureAwait(false);
                    break;

                case MessageTypes.ConflictResolve:
                    await HandleConflictResolveAsync(envelope, ct).ConfigureAwait(false);
                    break;

                default:
                    Console.WriteLine($"[?] Nhận gói tin không hỗ trợ từ {SessionId}: Type = {envelope.Type}");
                    break;
            }
        }

        private async Task HandleRegisterBranchAsync(MessageEnvelope envelope, CancellationToken ct)
        {
            RegisterBranchRequest? request = envelope.GetData<RegisterBranchRequest>();

            if (request == null || string.IsNullOrWhiteSpace(request.BranchId))
            {
                var badResponse = new RegisterBranchResponse
                {
                    Success = false,
                    Message = "Mã chi nhánh không được để trống."
                };
                await SendResponseAsync(MessageTypes.RegisterBranchResponse, badResponse, envelope.MessageId, ct).ConfigureAwait(false);
                return;
            }

            Console.WriteLine($"[->] Session {SessionId} đăng ký chi nhánh: {request.BranchId} - {request.BranchName}");

            RegisterBranchResponse response = _branchService.RegisterBranch(request);

            if (response.Success)
            {
                BranchId = request.BranchId.Trim();
            }

            await SendResponseAsync(MessageTypes.RegisterBranchResponse, response, envelope.MessageId, ct).ConfigureAwait(false);
            Console.WriteLine($"[<-] Phản hồi {request.BranchId}: Success={response.Success} | {response.Message}");
        }

        private async Task HandleHeartbeatAsync(MessageEnvelope envelope, CancellationToken ct)
        {
            HeartbeatPayload? ping = envelope.GetData<HeartbeatPayload>();
            if (string.IsNullOrWhiteSpace(BranchId) && !string.IsNullOrWhiteSpace(ping?.BranchId))
            {
                BranchId = ping.BranchId.Trim();
            }

            var ack = new HeartbeatPayload
            {
                BranchId = BranchId ?? ping?.BranchId ?? string.Empty,
                TimestampUtc = DateTime.UtcNow
            };
            await SendResponseAsync(MessageTypes.HeartbeatAck, ack, envelope.MessageId, ct).ConfigureAwait(false);
        }

        private async Task HandleSyncPullAsync(MessageEnvelope envelope, CancellationToken ct)
        {
            SyncPullRequest? request = envelope.GetData<SyncPullRequest>();
            string branchId = request?.BranchId?.Trim() ?? BranchId ?? string.Empty;
            if (string.IsNullOrWhiteSpace(BranchId) && !string.IsNullOrWhiteSpace(branchId))
            {
                BranchId = branchId;
            }

            SyncSnapshotResponse snapshot = _syncService.GetSnapshot(branchId);
            await SendResponseAsync(MessageTypes.SyncSnapshot, snapshot, envelope.MessageId, ct).ConfigureAwait(false);
            Console.WriteLine($"[<-] Gửi SYNC_SNAPSHOT ({snapshot.Products.Count} SKU, {snapshot.Conflicts.Count} conflicts) cho {branchId}");
        }

        private async Task HandleSyncPushAsync(MessageEnvelope envelope, CancellationToken ct)
        {
            SyncPushRequest? request = envelope.GetData<SyncPushRequest>();
            if (request is null)
            {
                await SendResponseAsync(MessageTypes.SyncPushResult, new SyncPushResultResponse(), envelope.MessageId, ct).ConfigureAwait(false);
                return;
            }

            if (string.IsNullOrWhiteSpace(request.BranchId) && !string.IsNullOrWhiteSpace(BranchId))
            {
                request.BranchId = BranchId;
            }
            else if (string.IsNullOrWhiteSpace(BranchId) && !string.IsNullOrWhiteSpace(request.BranchId))
            {
                BranchId = request.BranchId.Trim();
            }

            (SyncPushResultResponse response, List<ProductUpdatedNotification> broadcasts) = _syncService.ProcessSyncPush(request);
            await SendResponseAsync(MessageTypes.SyncPushResult, response, envelope.MessageId, ct).ConfigureAwait(false);

            foreach (SyncOperationResultDto res in response.Results)
            {
                Console.WriteLine($"[SYNC] {request.BranchId} | Op={res.OperationId} | {res.Status} | {res.Message}");
            }

            foreach (ProductUpdatedNotification notification in broadcasts)
            {
                await _broadcastAsync(notification, SessionId, ct).ConfigureAwait(false);
            }
        }

        private async Task HandleConflictResolveAsync(MessageEnvelope envelope, CancellationToken ct)
        {
            ConflictResolveRequest? request = envelope.GetData<ConflictResolveRequest>();
            if (request is null)
            {
                await SendResponseAsync(
                    MessageTypes.ConflictResolveResponse,
                    new ConflictResolveResponse { Success = false, Message = "Yêu cầu xử lý xung đột trống." },
                    envelope.MessageId,
                    ct).ConfigureAwait(false);
                return;
            }

            (ConflictResolveResponse response, ProductUpdatedNotification? broadcast) = _syncService.ResolveConflict(request);
            await SendResponseAsync(MessageTypes.ConflictResolveResponse, response, envelope.MessageId, ct).ConfigureAwait(false);
            Console.WriteLine($"[CONFLICT] {request.ConflictId} | Choice={request.Choice} | Success={response.Success} | {response.Message}");

            if (broadcast is not null)
            {
                await _broadcastAsync(broadcast, SessionId, ct).ConfigureAwait(false);
            }
        }

        private Task SendResponseAsync<T>(string type, T data, string messageId, CancellationToken ct)
        {
            MessageEnvelope reply = MessageEnvelope.Create(type, data, messageId);
            return SendEnvelopeAsync(reply, ct);
        }

        public void Close()
        {
            try { _stream.Close(); } catch { }
            try { _client.Close(); } catch { }
        }
    }
}

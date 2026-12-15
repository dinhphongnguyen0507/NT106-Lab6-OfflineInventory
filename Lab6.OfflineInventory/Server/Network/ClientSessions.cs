using System.Net.Sockets;
using Lab6.Shared.DTOs;
using Lab6.Shared.Protocol;
using Server.Services; // Nếu project Server dùng namespace gốc là Lab6.Server thì đổi thành Lab6.Server.Services

namespace Server.Network // Hoặc Lab6.Server.Network
{
    public class ClientSession
    {
        public string SessionId { get; } = Guid.NewGuid().ToString("N")[..8];
        public string? BranchId { get; private set; }
        public string RemoteEndPoint { get; }

        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly BranchRegistrationService _branchService;
        private readonly Action<string> _onDisconnected;
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        public ClientSession(
            TcpClient client,
            BranchRegistrationService branchService,
            Action<string> onDisconnected)
        {
            _client = client;
            _stream = client.GetStream();
            _branchService = branchService;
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
                    MessageEnvelope? envelope = await PacketHelper.ReceiveAsync(_stream);

                    // ReceiveAsync trả về null khi Client chủ động đóng kết nối
                    if (envelope == null)
                        break;

                    await HandleEnvelopeAsync(envelope, ct);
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

        private async Task HandleEnvelopeAsync(MessageEnvelope envelope, CancellationToken ct)
        {
            if (envelope.Type == MessageTypes.RegisterBranch)
            {
                await HandleRegisterBranchAsync(envelope, ct);
            }
            else
            {
                Console.WriteLine($"[?] Nhận gói tin chưa hỗ trợ ở Chặng 1 từ {SessionId}: Type = {envelope.Type}");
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
                await SendResponseAsync(MessageTypes.RegisterBranchResponse, badResponse, envelope.MessageId, ct);
                return;
            }

            Console.WriteLine($"[->] Session {SessionId} đăng ký chi nhánh: {request.BranchId} - {request.BranchName}");

            // Gọi Service của Phong (TV3) - nếu Phong viết hàm async thì sửa thành: await _branchService.RegisterBranchAsync(request)
            RegisterBranchResponse response = _branchService.RegisterBranch(request);

            if (response.Success)
            {
                BranchId = request.BranchId;
            }

            await SendResponseAsync(MessageTypes.RegisterBranchResponse, response, envelope.MessageId, ct);
            Console.WriteLine($"[<-] Phản hồi {request.BranchId}: Success={response.Success} | {response.Message}");
        }

        private async Task SendResponseAsync<T>(string type, T data, string messageId, CancellationToken ct)
        {
            // Khớp chính xác signature Create<T> ở dòng 32 file MessageEnvelope.cs
            MessageEnvelope reply = MessageEnvelope.Create(type, data, messageId);

            await _sendLock.WaitAsync(ct);
            try
            {
                await PacketHelper.SendAsync(_stream, reply);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public void Close()
        {
            try { _stream.Close(); } catch { }
            try { _client.Close(); } catch { }
        }
    }
}
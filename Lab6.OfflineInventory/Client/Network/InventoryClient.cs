using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Lab6.Shared.DTOs;
using Lab6.Shared.Protocol;

namespace Client.Network
{
    /// <summary>
    /// Quản lý kết nối TCP và giao tiếp thông điệp giữa ứng dụng WinForms Client và Server.
    /// </summary>
    public class InventoryClient : IDisposable
    {
        public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(5);
        public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(10);

        private readonly object _stateLock = new();
        private readonly SemaphoreSlim _ioLock = new(1, 1);
        private readonly TimeSpan _connectTimeout;
        private readonly TimeSpan _requestTimeout;

        private TcpClient? _tcpClient;
        private NetworkStream? _stream;
        private CancellationTokenSource? _connectionCts;
        private string? _serverIp;
        private int? _serverPort;
        private bool _disposed;

        /// <summary>
        /// Khởi tạo <see cref="InventoryClient"/> với thời gian chờ mặc định.
        /// </summary>
        public InventoryClient()
            : this(DefaultConnectTimeout, DefaultRequestTimeout)
        {
        }

        /// <summary>
        /// Khởi tạo <see cref="InventoryClient"/> với thời gian chờ kết nối và phản hồi tùy chỉnh.
        /// </summary>
        /// <param name="connectTimeout">Thời gian chờ tối đa khi kết nối tới Server.</param>
        /// <param name="requestTimeout">Thời gian chờ tối đa cho một cặp gửi Request / nhận Response.</param>
        public InventoryClient(TimeSpan connectTimeout, TimeSpan requestTimeout)
        {
            if (connectTimeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(connectTimeout),
                    connectTimeout,
                    "Thời gian chờ kết nối phải lớn hơn 0.");
            }

            if (requestTimeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(requestTimeout),
                    requestTimeout,
                    "Thời gian chờ phản hồi phải lớn hơn 0.");
            }

            _connectTimeout = connectTimeout;
            _requestTimeout = requestTimeout;
        }

        /// <summary>
        /// Trạng thái kết nối hiện tại tới Server.
        /// </summary>
        public bool IsConnected
        {
            get
            {
                lock (_stateLock)
                {
                    return IsConnectionAliveNoLock();
                }
            }
        }

        /// <summary>
        /// Địa chỉ IP hoặc tên máy chủ Server đang kết nối (nếu có).
        /// </summary>
        public string? ServerIp
        {
            get
            {
                lock (_stateLock)
                {
                    return _serverIp;
                }
            }
        }

        /// <summary>
        /// Cổng Server đang kết nối (nếu có).
        /// </summary>
        public int? ServerPort
        {
            get
            {
                lock (_stateLock)
                {
                    return _serverPort;
                }
            }
        }

        /// <summary>
        /// Thiết lập kết nối TCP tới Server theo địa chỉ IP/hostname và cổng chỉ định.
        /// Nếu đang có kết nối cũ, kết nối cũ sẽ được đóng trước khi tạo kết nối mới.
        /// </summary>
        /// <param name="ip">Địa chỉ IP hoặc tên máy chủ của Server.</param>
        /// <param name="port">Cổng lắng nghe của Server (1..65535).</param>
        /// <param name="cancellationToken">Token hủy thao tác kết nối.</param>
        public async Task ConnectAsync(string ip, int port, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            if (string.IsNullOrWhiteSpace(ip))
            {
                throw new ArgumentException("Địa chỉ IP hoặc tên máy chủ không được để trống.", nameof(ip));
            }

            if (port is < 1 or > IPEndPoint.MaxPort)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(port),
                    port,
                    $"Cổng kết nối phải nằm trong khoảng từ 1 đến {IPEndPoint.MaxPort}.");
            }

            string targetHost = ip.Trim();

            // Đóng kết nối hiện tại (nếu có) để hủy thao tác cũ trước khi chờ khóa I/O.
            DisconnectCore();

            await WaitForIoLockAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();

                // Đảm bảo không còn kết nối nào tồn tại nếu có luồng khác vừa kết nối trước khi vào khóa.
                DisconnectCore();

                IPAddress? parsedAddress = IPAddress.TryParse(targetHost, out IPAddress? addr) ? addr : null;
                TcpClient tcpClient = parsedAddress is not null
                    ? new TcpClient(parsedAddress.AddressFamily)
                    : new TcpClient();

                var connectionCts = new CancellationTokenSource();
                CancellationToken connectionToken = connectionCts.Token;

                using var timeoutCts = new CancellationTokenSource(_connectTimeout);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    connectionToken,
                    timeoutCts.Token);

                lock (_stateLock)
                {
                    if (_disposed)
                    {
                        DisposeQuietly(tcpClient);
                        DisposeQuietly(connectionCts);
                        throw new ObjectDisposedException(nameof(InventoryClient));
                    }

                    _connectionCts = connectionCts;
                }

                NetworkStream? stream = null;
                try
                {
                    if (parsedAddress is not null)
                    {
                        await tcpClient.ConnectAsync(parsedAddress, port, linkedCts.Token).ConfigureAwait(false);
                    }
                    else
                    {
                        await tcpClient.ConnectAsync(targetHost, port, linkedCts.Token).ConfigureAwait(false);
                    }

                    stream = tcpClient.GetStream();

                    lock (_stateLock)
                    {
                        if (_disposed)
                        {
                            throw new ObjectDisposedException(nameof(InventoryClient));
                        }

                        if (!ReferenceEquals(_connectionCts, connectionCts) || connectionToken.IsCancellationRequested)
                        {
                            throw new IOException($"Quá trình kết nối tới Server ({targetHost}:{port}) đã bị hủy.");
                        }

                        _tcpClient = tcpClient;
                        _stream = stream;
                        _serverIp = targetHost;
                        _serverPort = port;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    CleanupFailedConnect(tcpClient, stream, connectionCts);
                    throw;
                }
                catch (OperationCanceledException ex) when (connectionToken.IsCancellationRequested)
                {
                    CleanupFailedConnect(tcpClient, stream, connectionCts);
                    if (_disposed)
                    {
                        throw new ObjectDisposedException(nameof(InventoryClient), ex);
                    }

                    throw new IOException($"Quá trình kết nối tới Server ({targetHost}:{port}) đã bị hủy.", ex);
                }
                catch (OperationCanceledException ex)
                {
                    CleanupFailedConnect(tcpClient, stream, connectionCts);
                    throw new TimeoutException(
                        $"Không thể kết nối tới Server ({targetHost}:{port}): hết thời gian chờ sau {_connectTimeout.TotalSeconds:0.#} giây.",
                        ex);
                }
                catch (SocketException ex)
                {
                    CleanupFailedConnect(tcpClient, stream, connectionCts);
                    throw new IOException(
                        $"Không thể kết nối tới Server ({targetHost}:{port}). {DescribeSocketError(ex)}",
                        ex);
                }
                catch (Exception ex) when (ex is not IOException and not ObjectDisposedException)
                {
                    CleanupFailedConnect(tcpClient, stream, connectionCts);
                    throw new IOException(
                        $"Không thể kết nối tới Server ({targetHost}:{port}): {ex.Message}",
                        ex);
                }
                catch
                {
                    CleanupFailedConnect(tcpClient, stream, connectionCts);
                    throw;
                }
            }
            finally
            {
                ReleaseIoLockSafely();
            }
        }

        /// <summary>
        /// Gửi yêu cầu đăng ký chi nhánh tới Server và trả về kết quả phản hồi.
        /// </summary>
        /// <param name="branchId">Mã chi nhánh cần đăng ký.</param>
        /// <param name="branchName">Tên chi nhánh cần đăng ký.</param>
        /// <param name="cancellationToken">Token hủy thao tác gửi/nhận.</param>
        /// <returns>Đối tượng <see cref="RegisterBranchResponse"/> phản hồi từ Server.</returns>
        public async Task<RegisterBranchResponse> RegisterBranchAsync(
            string branchId,
            string branchName,
            CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            if (string.IsNullOrWhiteSpace(branchId))
            {
                throw new ArgumentException("Mã chi nhánh không được để trống.", nameof(branchId));
            }

            if (string.IsNullOrWhiteSpace(branchName))
            {
                throw new ArgumentException("Tên chi nhánh không được để trống.", nameof(branchName));
            }

            var request = new RegisterBranchRequest
            {
                BranchId = branchId.Trim(),
                BranchName = branchName.Trim()
            };

            MessageEnvelope requestEnvelope = MessageEnvelope.Create(MessageTypes.RegisterBranch, request);

            MessageEnvelope responseEnvelope = await SendAndReceiveAsync(requestEnvelope, cancellationToken)
                .ConfigureAwait(false);

            return ParseRegisterBranchResponse(responseEnvelope);
        }

        /// <summary>
        /// Đóng kết nối TCP hiện tại và giải phóng tài nguyên mạng.
        /// Đối tượng <see cref="InventoryClient"/> vẫn có thể tái sử dụng để gọi <see cref="ConnectAsync"/> lại.
        /// </summary>
        public void Disconnect()
        {
            DisconnectCore();
        }

        /// <summary>
        /// Đóng kết nối và giải phóng toàn bộ tài nguyên của <see cref="InventoryClient"/>.
        /// </summary>
        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposing)
            {
                return;
            }

            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            DisconnectCore();
            DisposeQuietly(_ioLock);
        }

        private async Task<MessageEnvelope> SendAndReceiveAsync(
            MessageEnvelope requestEnvelope,
            CancellationToken cancellationToken)
        {
            await WaitForIoLockAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();

                NetworkStream stream;
                CancellationToken connectionToken;
                CancellationTokenSource timeoutCts;
                CancellationTokenSource linkedCts;
                bool peerClosedWhileIdle;

                lock (_stateLock)
                {
                    if (_tcpClient is null || _stream is null || _connectionCts is null)
                    {
                        throw new InvalidOperationException(
                            "Chưa kết nối tới Server. Vui lòng gọi ConnectAsync trước khi gửi yêu cầu.");
                    }

                    peerClosedWhileIdle = !IsConnectionAliveNoLock();
                    stream = _stream;
                    connectionToken = _connectionCts.Token;
                    timeoutCts = new CancellationTokenSource(_requestTimeout);
                    linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken,
                        connectionToken,
                        timeoutCts.Token);
                }

                using (timeoutCts)
                using (linkedCts)
                {
                    if (peerClosedWhileIdle)
                    {
                        DisconnectCore();
                        throw new IOException("Server đã ngắt kết nối.");
                    }

                    try
                    {
                        await PacketHelper.SendAsync(stream, requestEnvelope, linkedCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        DisconnectCore();
                        throw;
                    }
                    catch (OperationCanceledException ex) when (connectionToken.IsCancellationRequested)
                    {
                        if (_disposed)
                        {
                            throw new ObjectDisposedException(nameof(InventoryClient), ex);
                        }

                        throw new IOException("Kết nối tới Server đã bị đóng khi đang gửi yêu cầu.", ex);
                    }
                    catch (OperationCanceledException ex)
                    {
                        DisconnectCore();
                        throw new TimeoutException(
                            $"Hết thời gian chờ khi gửi yêu cầu tới Server sau {_requestTimeout.TotalSeconds:0.#} giây.",
                            ex);
                    }
                    catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
                    {
                        DisconnectCore();

                        if (_disposed)
                        {
                            throw new ObjectDisposedException(nameof(InventoryClient), ex);
                        }

                        if (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                        {
                            throw new TimeoutException(
                                $"Hết thời gian chờ khi gửi yêu cầu tới Server sau {_requestTimeout.TotalSeconds:0.#} giây.",
                                ex);
                        }

                        if (cancellationToken.IsCancellationRequested)
                        {
                            throw new OperationCanceledException("Thao tác gửi yêu cầu đã bị hủy.", ex, cancellationToken);
                        }

                        throw new IOException("Mất kết nối tới Server khi gửi yêu cầu.", ex);
                    }

                    MessageEnvelope? responseEnvelope;
                    try
                    {
                        responseEnvelope = await PacketHelper.ReceiveAsync(stream, linkedCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        DisconnectCore();
                        throw;
                    }
                    catch (OperationCanceledException ex) when (connectionToken.IsCancellationRequested)
                    {
                        if (_disposed)
                        {
                            throw new ObjectDisposedException(nameof(InventoryClient), ex);
                        }

                        throw new IOException("Kết nối tới Server đã bị đóng trong khi chờ phản hồi.", ex);
                    }
                    catch (OperationCanceledException ex)
                    {
                        DisconnectCore();
                        throw new TimeoutException(
                            $"Request không nhận được phản hồi từ Server sau {_requestTimeout.TotalSeconds:0.#} giây.",
                            ex);
                    }
                    catch (EndOfStreamException ex)
                    {
                        DisconnectCore();
                        throw new IOException("Server đã ngắt kết nối đột ngột trước khi hoàn tất phản hồi.", ex);
                    }
                    catch (InvalidDataException ex)
                    {
                        DisconnectCore();
                        throw new InvalidDataException($"Nhận dữ liệu không hợp lệ từ Server: {ex.Message}", ex);
                    }
                    catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
                    {
                        DisconnectCore();

                        if (_disposed)
                        {
                            throw new ObjectDisposedException(nameof(InventoryClient), ex);
                        }

                        if (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                        {
                            throw new TimeoutException(
                                $"Request không nhận được phản hồi từ Server sau {_requestTimeout.TotalSeconds:0.#} giây.",
                                ex);
                        }

                        if (cancellationToken.IsCancellationRequested)
                        {
                            throw new OperationCanceledException("Thao tác chờ phản hồi đã bị hủy.", ex, cancellationToken);
                        }

                        throw new IOException("Mất kết nối tới Server trong khi chờ phản hồi.", ex);
                    }

                    if (responseEnvelope is null)
                    {
                        DisconnectCore();
                        throw new IOException("Server đã ngắt kết nối và không gửi phản hồi.");
                    }

                    return responseEnvelope;
                }
            }
            finally
            {
                ReleaseIoLockSafely();
            }
        }

        private static RegisterBranchResponse ParseRegisterBranchResponse(MessageEnvelope responseEnvelope)
        {
            if (!string.Equals(responseEnvelope.Type, MessageTypes.RegisterBranchResponse, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Loại thông điệp phản hồi không hợp lệ: nhận '{responseEnvelope.Type}', mong đợi '{MessageTypes.RegisterBranchResponse}'.");
            }

            if (responseEnvelope.Data is null || responseEnvelope.Data.Value.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException(
                    "Phản hồi từ Server không chứa dữ liệu RegisterBranchResponse hợp lệ.");
            }

            if (!HasPropertyCaseInsensitive(responseEnvelope.Data.Value, nameof(RegisterBranchResponse.Success)))
            {
                throw new InvalidDataException(
                    "Dữ liệu RegisterBranchResponse từ Server bị thiếu trường 'success'.");
            }

            RegisterBranchResponse? response;
            try
            {
                response = responseEnvelope.GetData<RegisterBranchResponse>();
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException(
                    "Không thể giải mã dữ liệu RegisterBranchResponse từ Server.",
                    ex);
            }

            if (response is null)
            {
                throw new InvalidDataException(
                    "Phản hồi từ Server không chứa dữ liệu RegisterBranchResponse.");
            }

            response.Message ??= string.Empty;
            return response;
        }

        private static bool HasPropertyCaseInsensitive(JsonElement element, string propertyName)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsConnectionAliveNoLock()
        {
            if (_disposed || _tcpClient is null || _stream is null || !_tcpClient.Connected)
            {
                return false;
            }

            try
            {
                Socket socket = _tcpClient.Client;
                return !(socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0);
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch (SocketException)
            {
                return false;
            }
        }

        private void DisconnectCore()
        {
            TcpClient? tcpClient;
            NetworkStream? stream;
            CancellationTokenSource? connectionCts;

            lock (_stateLock)
            {
                tcpClient = _tcpClient;
                stream = _stream;
                connectionCts = _connectionCts;

                _tcpClient = null;
                _stream = null;
                _connectionCts = null;
                _serverIp = null;
                _serverPort = null;
            }

            if (connectionCts is not null)
            {
                try
                {
                    connectionCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                DisposeQuietly(connectionCts);
            }

            DisposeQuietly(stream);
            DisposeQuietly(tcpClient);
        }

        private void CleanupFailedConnect(
            TcpClient tcpClient,
            NetworkStream? stream,
            CancellationTokenSource connectionCts)
        {
            bool ownsCts = false;
            lock (_stateLock)
            {
                if (ReferenceEquals(_connectionCts, connectionCts))
                {
                    _connectionCts = null;
                    ownsCts = true;
                }
            }

            DisposeQuietly(stream);
            DisposeQuietly(tcpClient);

            if (ownsCts)
            {
                DisposeQuietly(connectionCts);
            }
        }

        private async Task WaitForIoLockAsync(CancellationToken cancellationToken)
        {
            try
            {
                await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (ObjectDisposedException ex)
            {
                throw new ObjectDisposedException(nameof(InventoryClient), ex);
            }
        }

        private void ReleaseIoLockSafely()
        {
            try
            {
                _ioLock.Release();
            }
            catch (ObjectDisposedException)
            {
                // Đối tượng đã bị Dispose trong lúc thao tác đang kết thúc.
            }
        }

        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        private static string DescribeSocketError(SocketException ex) => ex.SocketErrorCode switch
        {
            SocketError.ConnectionRefused => "Server không hoạt động hoặc từ chối kết nối.",
            SocketError.HostNotFound or SocketError.TryAgain => "Không tìm thấy địa chỉ máy chủ.",
            SocketError.TimedOut => "Kết nối tới Server bị quá thời gian chờ.",
            SocketError.NetworkUnreachable or SocketError.HostUnreachable => "Không thể truy cập tới mạng hoặc máy chủ đích.",
            _ => $"Lỗi mạng ({ex.SocketErrorCode}): {ex.Message}"
        };

        private static void DisposeQuietly(IDisposable? disposable)
        {
            if (disposable is null)
            {
                return;
            }

            try
            {
                disposable.Dispose();
            }
            catch
            {
                // Bỏ qua lỗi khi giải phóng tài nguyên đã đóng.
            }
        }
    }
}

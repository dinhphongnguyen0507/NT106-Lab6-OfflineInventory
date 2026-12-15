using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Lab6.Shared.DTOs;
using Lab6.Shared.Protocol;

namespace Client.Network
{
    /// <summary>
    /// Full-duplex TCP client supporting concurrent request/response correlation and server push notifications.
    /// </summary>
    public class InventoryClient : IDisposable
    {
        public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(5);
        public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(10);

        private readonly object _stateLock = new();
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private readonly ConcurrentDictionary<string, TaskCompletionSource<MessageEnvelope>> _pendingRequests = new();
        private readonly TimeSpan _connectTimeout;
        private readonly TimeSpan _requestTimeout;

        private TcpClient? _tcpClient;
        private NetworkStream? _stream;
        private CancellationTokenSource? _connectionCts;
        private Task? _receiveLoopTask;
        private string? _serverIp;
        private int? _serverPort;
        private bool _disposed;

        public event Action<ProductUpdatedNotification>? ProductUpdatedReceived;
        public event Action<bool>? ConnectionStatusChanged;

        public InventoryClient()
            : this(DefaultConnectTimeout, DefaultRequestTimeout)
        {
        }

        public InventoryClient(TimeSpan connectTimeout, TimeSpan requestTimeout)
        {
            if (connectTimeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(connectTimeout), connectTimeout, "Connect timeout must be positive.");
            }

            if (requestTimeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(requestTimeout), requestTimeout, "Request timeout must be positive.");
            }

            _connectTimeout = connectTimeout;
            _requestTimeout = requestTimeout;
        }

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

        public async Task ConnectAsync(string ip, int port, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            if (string.IsNullOrWhiteSpace(ip))
            {
                throw new ArgumentException("Server IP/hostname must not be empty.", nameof(ip));
            }

            if (port is < 1 or > IPEndPoint.MaxPort)
            {
                throw new ArgumentOutOfRangeException(nameof(port), port, $"Port must be between 1 and {IPEndPoint.MaxPort}.");
            }

            string targetHost = ip.Trim();
            DisconnectCore(notifyIfConnected: false);

            IPAddress? parsedAddress = IPAddress.TryParse(targetHost, out IPAddress? addr) ? addr : null;
            TcpClient tcpClient = parsedAddress is not null
                ? new TcpClient(parsedAddress.AddressFamily)
                : new TcpClient();

            var connectionCts = new CancellationTokenSource();
            using var timeoutCts = new CancellationTokenSource(_connectTimeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                connectionCts.Token,
                timeoutCts.Token);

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

                    _tcpClient = tcpClient;
                    _stream = stream;
                    _connectionCts = connectionCts;
                    _serverIp = targetHost;
                    _serverPort = port;
                    _receiveLoopTask = Task.Run(() => ReceiveLoopAsync(stream, connectionCts));
                }

                ConnectionStatusChanged?.Invoke(true);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CleanupConnectFailure(tcpClient, stream, connectionCts);
                throw;
            }
            catch (OperationCanceledException ex)
            {
                CleanupConnectFailure(tcpClient, stream, connectionCts);
                throw new TimeoutException(
                    $"Không thể kết nối tới Server ({targetHost}:{port}): hết thời gian chờ sau {_connectTimeout.TotalSeconds:0.#} giây.",
                    ex);
            }
            catch (SocketException ex)
            {
                CleanupConnectFailure(tcpClient, stream, connectionCts);
                throw new IOException(
                    $"Không thể kết nối tới Server ({targetHost}:{port}). {DescribeSocketError(ex)}",
                    ex);
            }
            catch (Exception ex) when (ex is not IOException and not ObjectDisposedException)
            {
                CleanupConnectFailure(tcpClient, stream, connectionCts);
                throw new IOException(
                    $"Không thể kết nối tới Server ({targetHost}:{port}): {ex.Message}",
                    ex);
            }
            catch
            {
                CleanupConnectFailure(tcpClient, stream, connectionCts);
                throw;
            }
        }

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
            MessageEnvelope responseEnvelope = await SendAndReceiveAsync(requestEnvelope, _requestTimeout, cancellationToken)
                .ConfigureAwait(false);

            return ParseRegisterBranchResponse(responseEnvelope);
        }

        public async Task SendHeartbeatAsync(
            string branchId,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            var payload = new HeartbeatPayload
            {
                BranchId = branchId,
                TimestampUtc = DateTime.UtcNow
            };

            MessageEnvelope envelope = MessageEnvelope.Create(MessageTypes.Heartbeat, payload);
            MessageEnvelope response = await SendAndReceiveAsync(
                envelope,
                timeout ?? TimeSpan.FromMilliseconds(2500),
                cancellationToken).ConfigureAwait(false);

            if (!string.Equals(response.Type, MessageTypes.HeartbeatAck, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Unexpected heartbeat response type: {response.Type}");
            }
        }

        public async Task<SyncSnapshotResponse> PullSnapshotAsync(
            string branchId,
            CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            var request = new SyncPullRequest { BranchId = branchId };
            MessageEnvelope envelope = MessageEnvelope.Create(MessageTypes.SyncPull, request);
            MessageEnvelope response = await SendAndReceiveAsync(envelope, _requestTimeout, cancellationToken)
                .ConfigureAwait(false);

            if (!string.Equals(response.Type, MessageTypes.SyncSnapshot, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Unexpected pull response type: {response.Type}");
            }

            return response.GetData<SyncSnapshotResponse>() ?? new SyncSnapshotResponse();
        }

        public async Task<SyncPushResultResponse> PushOperationsAsync(
            string branchId,
            List<InventoryOperationDto> operations,
            CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            var request = new SyncPushRequest
            {
                BranchId = branchId,
                Operations = operations
            };

            MessageEnvelope envelope = MessageEnvelope.Create(MessageTypes.SyncPush, request);
            MessageEnvelope response = await SendAndReceiveAsync(envelope, _requestTimeout, cancellationToken)
                .ConfigureAwait(false);

            if (!string.Equals(response.Type, MessageTypes.SyncPushResult, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Unexpected push response type: {response.Type}");
            }

            return response.GetData<SyncPushResultResponse>() ?? new SyncPushResultResponse();
        }

        public async Task<ConflictResolveResponse> ResolveConflictAsync(
            ConflictResolveRequest request,
            CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            MessageEnvelope envelope = MessageEnvelope.Create(MessageTypes.ConflictResolve, request);
            MessageEnvelope response = await SendAndReceiveAsync(envelope, _requestTimeout, cancellationToken)
                .ConfigureAwait(false);

            if (!string.Equals(response.Type, MessageTypes.ConflictResolveResponse, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Unexpected conflict resolve response type: {response.Type}");
            }

            return response.GetData<ConflictResolveResponse>()
                ?? new ConflictResolveResponse { Success = false, Message = "Phản hồi rỗng từ Server." };
        }

        public void Disconnect()
        {
            DisconnectCore(notifyIfConnected: true);
        }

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

            DisconnectCore(notifyIfConnected: false);
            DisposeQuietly(_sendLock);
        }

        private async Task<MessageEnvelope> SendAndReceiveAsync(
            MessageEnvelope requestEnvelope,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            NetworkStream stream;
            CancellationToken connectionToken;

            lock (_stateLock)
            {
                ThrowIfDisposed();

                if (_tcpClient is null || _stream is null || _connectionCts is null || !IsConnectionAliveNoLock())
                {
                    throw new IOException("Chưa kết nối hoặc đã mất kết nối tới Server.");
                }

                stream = _stream;
                connectionToken = _connectionCts.Token;
            }

            var tcs = new TaskCompletionSource<MessageEnvelope>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_pendingRequests.TryAdd(requestEnvelope.MessageId, tcs))
            {
                throw new InvalidOperationException($"Duplicate MessageId: {requestEnvelope.MessageId}");
            }

            using var timeoutCts = new CancellationTokenSource(timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                connectionToken,
                timeoutCts.Token);

            try
            {
                await _sendLock.WaitAsync(linkedCts.Token).ConfigureAwait(false);
                try
                {
                    await PacketHelper.SendAsync(stream, requestEnvelope, linkedCts.Token).ConfigureAwait(false);
                }
                finally
                {
                    _sendLock.Release();
                }

                using CancellationTokenRegistration reg = linkedCts.Token.Register(() =>
                {
                    tcs.TrySetCanceled(linkedCts.Token);
                });

                return await tcs.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex) when (connectionToken.IsCancellationRequested)
            {
                throw new IOException("Kết nối tới Server đã bị đóng trong khi chờ phản hồi.", ex);
            }
            catch (OperationCanceledException ex)
            {
                DisconnectCore(notifyIfConnected: true);
                throw new TimeoutException(
                    $"Hết thời gian chờ phản hồi từ Server sau {timeout.TotalSeconds:0.#} giây.",
                    ex);
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                DisconnectCore(notifyIfConnected: true);
                throw new IOException("Mất kết nối tới Server khi giao tiếp.", ex);
            }
            finally
            {
                _pendingRequests.TryRemove(requestEnvelope.MessageId, out _);
            }
        }

        private async Task ReceiveLoopAsync(NetworkStream stream, CancellationTokenSource connectionCts)
        {
            CancellationToken ct = connectionCts.Token;
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    MessageEnvelope? envelope = await PacketHelper.ReceiveAsync(stream, ct).ConfigureAwait(false);
                    if (envelope is null)
                    {
                        break;
                    }

                    if (string.Equals(envelope.Type, MessageTypes.ProductUpdated, StringComparison.Ordinal))
                    {
                        ProductUpdatedNotification? notification = envelope.GetData<ProductUpdatedNotification>();
                        if (notification is not null)
                        {
                            try
                            {
                                ProductUpdatedReceived?.Invoke(notification);
                            }
                            catch
                            {
                            }
                        }
                        continue;
                    }

                    if (_pendingRequests.TryRemove(envelope.MessageId, out TaskCompletionSource<MessageEnvelope>? tcs))
                    {
                        tcs.TrySetResult(envelope);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
            finally
            {
                // Only tear down if this receive loop still owns the active connection
                bool isStillActive;
                lock (_stateLock)
                {
                    isStillActive = ReferenceEquals(_connectionCts, connectionCts);
                }

                if (isStillActive)
                {
                    DisconnectCore(notifyIfConnected: true);
                }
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
                throw new InvalidDataException("Phản hồi từ Server không chứa dữ liệu RegisterBranchResponse hợp lệ.");
            }

            RegisterBranchResponse? response = responseEnvelope.GetData<RegisterBranchResponse>();
            if (response is null)
            {
                throw new InvalidDataException("Phản hồi từ Server không chứa dữ liệu RegisterBranchResponse.");
            }

            response.Message ??= string.Empty;
            return response;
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
            catch
            {
                return false;
            }
        }

        private void DisconnectCore(bool notifyIfConnected)
        {
            TcpClient? tcpClient;
            NetworkStream? stream;
            CancellationTokenSource? connectionCts;
            bool wasConnected;

            lock (_stateLock)
            {
                wasConnected = _tcpClient is not null;
                tcpClient = _tcpClient;
                stream = _stream;
                connectionCts = _connectionCts;

                _tcpClient = null;
                _stream = null;
                _connectionCts = null;
                _receiveLoopTask = null;
                _serverIp = null;
                _serverPort = null;
            }

            if (connectionCts is not null)
            {
                try { connectionCts.Cancel(); } catch { }
                DisposeQuietly(connectionCts);
            }

            DisposeQuietly(stream);
            DisposeQuietly(tcpClient);

            foreach (KeyValuePair<string, TaskCompletionSource<MessageEnvelope>> kvp in _pendingRequests)
            {
                if (_pendingRequests.TryRemove(kvp.Key, out TaskCompletionSource<MessageEnvelope>? tcs))
                {
                    tcs.TrySetException(new IOException("Kết nối tới Server đã bị đóng."));
                }
            }

            if (wasConnected && notifyIfConnected)
            {
                ConnectionStatusChanged?.Invoke(false);
            }
        }

        private static void CleanupConnectFailure(
            TcpClient tcpClient,
            NetworkStream? stream,
            CancellationTokenSource connectionCts)
        {
            DisposeQuietly(stream);
            DisposeQuietly(tcpClient);
            DisposeQuietly(connectionCts);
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

            try { disposable.Dispose(); } catch { }
        }
    }
}

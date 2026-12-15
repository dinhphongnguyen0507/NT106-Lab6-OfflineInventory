using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Lab6.Shared.DTOs;
using Lab6.Shared.Protocol;

namespace Shared.Tests;

public class PacketHelperTests
{
    [Fact]
    public async Task SendAndReceive_RegisterBranchRequest_RoundTripSucceeds()
    {
        var request = new RegisterBranchRequest
        {
            BranchId = "BR-01",
            BranchName = "Chi nhánh Quận 1 - TP.HCM"
        };
        var envelope = MessageEnvelope.Create(MessageTypes.RegisterBranch, request, "msg-001");

        using var stream = new MemoryStream();
        await PacketHelper.SendAsync(stream, envelope);
        stream.Position = 0;

        MessageEnvelope? received = await PacketHelper.ReceiveAsync(stream);

        Assert.NotNull(received);
        Assert.Equal(MessageTypes.RegisterBranch, received.Type);
        Assert.Equal("msg-001", received.MessageId);

        RegisterBranchRequest? payload = received.GetData<RegisterBranchRequest>();
        Assert.NotNull(payload);
        Assert.Equal("BR-01", payload.BranchId);
        Assert.Equal("Chi nhánh Quận 1 - TP.HCM", payload.BranchName);
    }

    [Fact]
    public async Task SendAndReceive_RegisterBranchResponse_RoundTripSucceeds()
    {
        var response = new RegisterBranchResponse
        {
            Success = true,
            Message = "Đăng ký chi nhánh thành công"
        };
        var envelope = MessageEnvelope.Create(MessageTypes.RegisterBranchResponse, response, "msg-002");

        using var stream = new MemoryStream();
        await PacketHelper.SendAsync(stream, envelope);
        stream.Position = 0;

        MessageEnvelope? received = await PacketHelper.ReceiveAsync(stream);

        Assert.NotNull(received);
        Assert.Equal(MessageTypes.RegisterBranchResponse, received.Type);
        Assert.Equal("msg-002", received.MessageId);

        RegisterBranchResponse? payload = received.GetData<RegisterBranchResponse>();
        Assert.NotNull(payload);
        Assert.True(payload.Success);
        Assert.Equal("Đăng ký chi nhánh thành công", payload.Message);
    }

    [Fact]
    public async Task SendAsync_WritesBigEndianLengthPrefix()
    {
        var envelope = MessageEnvelope.Create(
            MessageTypes.RegisterBranch,
            new RegisterBranchRequest { BranchId = "B01", BranchName = "Hà Nội" },
            "msg-be");

        using var stream = new MemoryStream();
        await PacketHelper.SendAsync(stream, envelope);

        byte[] raw = stream.ToArray();
        Assert.True(raw.Length > PacketHelper.HeaderSize);

        int bigEndianLength = BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(0, PacketHelper.HeaderSize));
        int expectedPayloadLength = raw.Length - PacketHelper.HeaderSize;
        Assert.Equal(expectedPayloadLength, bigEndianLength);

        // Verify exact big-endian byte layout
        Assert.Equal((byte)((expectedPayloadLength >> 24) & 0xFF), raw[0]);
        Assert.Equal((byte)((expectedPayloadLength >> 16) & 0xFF), raw[1]);
        Assert.Equal((byte)((expectedPayloadLength >> 8) & 0xFF), raw[2]);
        Assert.Equal((byte)(expectedPayloadLength & 0xFF), raw[3]);
    }

    [Fact]
    public async Task ReceiveAsync_HandlesFragmentedStream_OneByteAtATime()
    {
        var envelope = MessageEnvelope.Create(
            MessageTypes.RegisterBranch,
            new RegisterBranchRequest { BranchId = "BR-FRAG", BranchName = "Đà Nẵng" },
            "msg-frag");

        using var buffer = new MemoryStream();
        await PacketHelper.SendAsync(buffer, envelope);
        buffer.Position = 0;

        using var fragmentedStream = new SingleByteReadStream(buffer);
        MessageEnvelope? received = await PacketHelper.ReceiveAsync(fragmentedStream);

        Assert.NotNull(received);
        Assert.Equal(MessageTypes.RegisterBranch, received.Type);
        Assert.Equal("msg-frag", received.MessageId);

        RegisterBranchRequest? payload = received.GetData<RegisterBranchRequest>();
        Assert.NotNull(payload);
        Assert.Equal("BR-FRAG", payload.BranchId);
        Assert.Equal("Đà Nẵng", payload.BranchName);
    }

    [Fact]
    public async Task SendAndReceive_MultipleSequentialMessages_OnSameStream()
    {
        var msg1 = MessageEnvelope.Create(
            MessageTypes.RegisterBranch,
            new RegisterBranchRequest { BranchId = "BR-1", BranchName = "Chi nhánh 1" },
            "id-1");
        var msg2 = MessageEnvelope.Create(
            MessageTypes.RegisterBranchResponse,
            new RegisterBranchResponse { Success = true, Message = "OK" },
            "id-2");
        var msg3 = MessageEnvelope.Create(MessageTypes.SyncPull, "id-3");

        using var stream = new MemoryStream();
        await PacketHelper.SendAsync(stream, msg1);
        await PacketHelper.SendAsync(stream, msg2);
        await PacketHelper.SendAsync(stream, msg3);
        stream.Position = 0;

        MessageEnvelope? r1 = await PacketHelper.ReceiveAsync(stream);
        MessageEnvelope? r2 = await PacketHelper.ReceiveAsync(stream);
        MessageEnvelope? r3 = await PacketHelper.ReceiveAsync(stream);
        MessageEnvelope? r4 = await PacketHelper.ReceiveAsync(stream);

        Assert.NotNull(r1);
        Assert.Equal("id-1", r1.MessageId);
        Assert.Equal("BR-1", r1.GetData<RegisterBranchRequest>()?.BranchId);

        Assert.NotNull(r2);
        Assert.Equal("id-2", r2.MessageId);
        Assert.True(r2.GetData<RegisterBranchResponse>()?.Success);

        Assert.NotNull(r3);
        Assert.Equal("id-3", r3.MessageId);
        Assert.Equal(MessageTypes.SyncPull, r3.Type);

        Assert.Null(r4);
    }

    [Fact]
    public async Task ReceiveAsync_EmptyStream_ReturnsNull()
    {
        using var stream = new MemoryStream();
        MessageEnvelope? received = await PacketHelper.ReceiveAsync(stream);

        Assert.Null(received);
    }

    [Fact]
    public async Task ReceiveAsync_TruncatedHeader_ThrowsEndOfStreamException()
    {
        using var stream = new MemoryStream([0x00, 0x00]);
        await Assert.ThrowsAsync<EndOfStreamException>(() => PacketHelper.ReceiveAsync(stream));
    }

    [Fact]
    public async Task ReceiveAsync_TruncatedPayload_ThrowsEndOfStreamException()
    {
        byte[] packet = new byte[PacketHelper.HeaderSize + 10];
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(0, PacketHelper.HeaderSize), 100);

        using var stream = new MemoryStream(packet);
        await Assert.ThrowsAsync<EndOfStreamException>(() => PacketHelper.ReceiveAsync(stream));
    }

    [Fact]
    public async Task ReceiveAsync_LengthExceedsMaxMessageSize_ThrowsInvalidDataException()
    {
        byte[] header = new byte[PacketHelper.HeaderSize];
        BinaryPrimitives.WriteInt32BigEndian(header, PacketHelper.MaxMessageSize + 1);

        using var stream = new MemoryStream(header);
        await Assert.ThrowsAsync<InvalidDataException>(() => PacketHelper.ReceiveAsync(stream));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ReceiveAsync_NonPositiveLength_ThrowsInvalidDataException(int invalidLength)
    {
        byte[] header = new byte[PacketHelper.HeaderSize];
        BinaryPrimitives.WriteInt32BigEndian(header, invalidLength);

        using var stream = new MemoryStream(header);
        await Assert.ThrowsAsync<InvalidDataException>(() => PacketHelper.ReceiveAsync(stream));
    }

    [Fact]
    public async Task SendAsync_PayloadExceedsMaxMessageSize_ThrowsInvalidOperationException()
    {
        string oversizedName = new('A', PacketHelper.MaxMessageSize);
        var envelope = MessageEnvelope.Create(
            MessageTypes.RegisterBranch,
            new RegisterBranchRequest { BranchId = "BR-BIG", BranchName = oversizedName });

        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<InvalidOperationException>(() => PacketHelper.SendAsync(stream, envelope));
    }

    [Fact]
    public async Task MessageEnvelope_NullData_RoundTripSucceeds()
    {
        var envelope = MessageEnvelope.Create(MessageTypes.SyncPull, "msg-null-data");

        using var stream = new MemoryStream();
        await PacketHelper.SendAsync(stream, envelope);
        stream.Position = 0;

        MessageEnvelope? received = await PacketHelper.ReceiveAsync(stream);

        Assert.NotNull(received);
        Assert.Equal(MessageTypes.SyncPull, received.Type);
        Assert.Equal("msg-null-data", received.MessageId);
        Assert.Null(received.GetData<RegisterBranchRequest>());
    }

    [Fact]
    public async Task SendAndReceive_OverLoopbackTcpSocket_WorksEndToEnd()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Task serverTask = Task.Run(async () =>
        {
            using TcpClient accepted = await listener.AcceptTcpClientAsync();
            await using NetworkStream serverStream = accepted.GetStream();

            MessageEnvelope? reqEnvelope = await PacketHelper.ReceiveAsync(serverStream);
            Assert.NotNull(reqEnvelope);
            Assert.Equal(MessageTypes.RegisterBranch, reqEnvelope.Type);

            RegisterBranchRequest? req = reqEnvelope.GetData<RegisterBranchRequest>();
            Assert.NotNull(req);
            Assert.Equal("CN-HCM-01", req.BranchId);
            Assert.Equal("Chi nhánh Sài Gòn", req.BranchName);

            var resp = new RegisterBranchResponse
            {
                Success = true,
                Message = $"Registered {req.BranchId}"
            };
            var respEnvelope = MessageEnvelope.Create(
                MessageTypes.RegisterBranchResponse,
                resp,
                reqEnvelope.MessageId);

            await PacketHelper.SendAsync(serverStream, respEnvelope);
        });

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        await using NetworkStream clientStream = client.GetStream();

        var request = new RegisterBranchRequest
        {
            BranchId = "CN-HCM-01",
            BranchName = "Chi nhánh Sài Gòn"
        };
        var reqEnvelope = MessageEnvelope.Create(MessageTypes.RegisterBranch, request, "tcp-001");

        await PacketHelper.SendAsync(clientStream, reqEnvelope);
        MessageEnvelope? respEnvelope = await PacketHelper.ReceiveAsync(clientStream);

        Assert.NotNull(respEnvelope);
        Assert.Equal(MessageTypes.RegisterBranchResponse, respEnvelope.Type);
        Assert.Equal("tcp-001", respEnvelope.MessageId);

        RegisterBranchResponse? response = respEnvelope.GetData<RegisterBranchResponse>();
        Assert.NotNull(response);
        Assert.True(response.Success);
        Assert.Equal("Registered CN-HCM-01", response.Message);

        await serverTask;
    }

    private sealed class SingleByteReadStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) =>
            count == 0 ? 0 : inner.Read(buffer, offset, 1);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            buffer.IsEmpty
                ? ValueTask.FromResult(0)
                : inner.ReadAsync(buffer[..1], cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

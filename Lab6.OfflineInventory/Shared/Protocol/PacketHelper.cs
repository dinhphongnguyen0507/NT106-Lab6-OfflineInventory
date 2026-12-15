using System.Buffers.Binary;
using System.Text.Json;

namespace Lab6.Shared.Protocol
{
    public static class PacketHelper
    {
        public const int HeaderSize = 4;
        public const int MaxMessageSize = 5 * 1024 * 1024;

        public static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        /// <summary>
        /// Serializes a <see cref="MessageEnvelope"/> as UTF-8 JSON prefixed with a 4-byte Big-Endian length and writes it to the stream.
        /// </summary>
        public static async Task SendAsync(
            Stream stream,
            MessageEnvelope envelope,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentNullException.ThrowIfNull(envelope);

            if (string.IsNullOrWhiteSpace(envelope.Type))
            {
                throw new ArgumentException("MessageEnvelope.Type must not be null or whitespace.", nameof(envelope));
            }

            byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
            if (payloadBytes.Length > MaxMessageSize)
            {
                throw new InvalidOperationException(
                    $"Message payload size ({payloadBytes.Length} bytes) exceeds the maximum allowed size ({MaxMessageSize} bytes).");
            }

            byte[] packet = new byte[HeaderSize + payloadBytes.Length];
            BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(0, HeaderSize), payloadBytes.Length);
            payloadBytes.CopyTo(packet.AsSpan(HeaderSize));

            await stream.WriteAsync(packet, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Reads a length-prefixed UTF-8 JSON packet from the stream and deserializes it into a <see cref="MessageEnvelope"/>.
        /// Returns <see langword="null"/> on a clean end-of-stream before the next packet header.
        /// </summary>
        public static async Task<MessageEnvelope?> ReceiveAsync(
            Stream stream,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(stream);

            byte[] headerBuffer = new byte[HeaderSize];
            bool hasHeader = await ReadHeaderAsync(stream, headerBuffer, cancellationToken).ConfigureAwait(false);
            if (!hasHeader)
            {
                return null;
            }

            int payloadLength = BinaryPrimitives.ReadInt32BigEndian(headerBuffer);
            if (payloadLength <= 0 || payloadLength > MaxMessageSize)
            {
                throw new InvalidDataException(
                    $"Invalid message length: {payloadLength} bytes. Allowed range is 1..{MaxMessageSize} bytes.");
            }

            byte[] payloadBytes = new byte[payloadLength];
            await ReadExactAsync(stream, payloadBytes, cancellationToken).ConfigureAwait(false);

            MessageEnvelope? envelope;
            try
            {
                envelope = JsonSerializer.Deserialize<MessageEnvelope>(payloadBytes, JsonOptions);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("Failed to deserialize MessageEnvelope JSON payload.", ex);
            }

            if (envelope is null || string.IsNullOrWhiteSpace(envelope.Type))
            {
                throw new InvalidDataException("Received MessageEnvelope is null or missing Type.");
            }

            return envelope;
        }

        private static async Task<bool> ReadHeaderAsync(
            Stream stream,
            byte[] headerBuffer,
            CancellationToken cancellationToken)
        {
            int totalRead = 0;
            while (totalRead < headerBuffer.Length)
            {
                int bytesRead = await stream.ReadAsync(
                    headerBuffer.AsMemory(totalRead, headerBuffer.Length - totalRead),
                    cancellationToken).ConfigureAwait(false);

                if (bytesRead == 0)
                {
                    if (totalRead == 0)
                    {
                        return false;
                    }

                    throw new EndOfStreamException(
                        $"Connection closed while reading packet header (read {totalRead} of {HeaderSize} bytes).");
                }

                totalRead += bytesRead;
            }

            return true;
        }

        private static async Task ReadExactAsync(
            Stream stream,
            byte[] buffer,
            CancellationToken cancellationToken)
        {
            int totalRead = 0;
            while (totalRead < buffer.Length)
            {
                int bytesRead = await stream.ReadAsync(
                    buffer.AsMemory(totalRead, buffer.Length - totalRead),
                    cancellationToken).ConfigureAwait(false);

                if (bytesRead == 0)
                {
                    throw new EndOfStreamException(
                        $"Connection closed before full payload was received (read {totalRead} of {buffer.Length} bytes).");
                }

                totalRead += bytesRead;
            }
        }
    }
}

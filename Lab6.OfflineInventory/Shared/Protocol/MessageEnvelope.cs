using System.Text.Json;

namespace Lab6.Shared.Protocol
{
    public class MessageEnvelope
    {
        public string Type { get; set; } = string.Empty;
        public string MessageId { get; set; } = Guid.NewGuid().ToString();
        public JsonElement? Data { get; set; }

        /// <summary>
        /// Creates a <see cref="MessageEnvelope"/> without a data payload.
        /// </summary>
        public static MessageEnvelope Create(string type, string? messageId = null)
        {
            if (string.IsNullOrWhiteSpace(type))
            {
                throw new ArgumentException("Message type must not be null or whitespace.", nameof(type));
            }

            return new MessageEnvelope
            {
                Type = type,
                MessageId = string.IsNullOrWhiteSpace(messageId) ? Guid.NewGuid().ToString() : messageId,
                Data = null
            };
        }

        /// <summary>
        /// Creates a <see cref="MessageEnvelope"/> with a JSON-serialized payload.
        /// </summary>
        public static MessageEnvelope Create<T>(string type, T? data, string? messageId = null)
        {
            if (string.IsNullOrWhiteSpace(type))
            {
                throw new ArgumentException("Message type must not be null or whitespace.", nameof(type));
            }

            JsonElement? element = data is null
                ? null
                : JsonSerializer.SerializeToElement(data, PacketHelper.JsonOptions);

            return new MessageEnvelope
            {
                Type = type,
                MessageId = string.IsNullOrWhiteSpace(messageId) ? Guid.NewGuid().ToString() : messageId,
                Data = element
            };
        }

        /// <summary>
        /// Deserializes the <see cref="Data"/> payload to <typeparamref name="T"/>.
        /// </summary>
        public T? GetData<T>()
        {
            if (Data is null || Data.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                return default;
            }

            return Data.Value.Deserialize<T>(PacketHelper.JsonOptions);
        }
    }
}

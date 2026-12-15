namespace Lab6.Shared.DTOs
{
    public class HeartbeatPayload
    {
        public string BranchId { get; set; } = string.Empty;
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    }
}

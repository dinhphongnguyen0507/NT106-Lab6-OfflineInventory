namespace Client.Data
{
    public class OutboxItemView
    {
        public string OperationId { get; set; } = string.Empty;
        public string BranchId { get; set; } = string.Empty;
        public string Sku { get; set; } = string.Empty;
        public string OperationType { get; set; } = string.Empty;
        public int QuantityDelta { get; set; }
        public string? NewName { get; set; }
        public int BaseNameVersion { get; set; }
        public string? Note { get; set; }
        public string Status { get; set; } = "PENDING";
        public string? ErrorMessage { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? SyncedAtUtc { get; set; }
    }
}

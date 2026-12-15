namespace Lab6.Shared.DTOs
{
    public class ConflictDto
    {
        public string ConflictId { get; set; } = string.Empty;
        public string OperationId { get; set; } = string.Empty;
        public string BranchId { get; set; } = string.Empty;
        public string Sku { get; set; } = string.Empty;
        public string ClientProposedName { get; set; } = string.Empty;
        public string ServerCurrentName { get; set; } = string.Empty;
        public int BaseNameVersion { get; set; }
        public int ServerNameVersion { get; set; }
        public string Status { get; set; } = "PENDING";
        public string? Resolution { get; set; }
        public string? WinningName { get; set; }
        public string? ResolvedByBranchId { get; set; }
        public DateTime DetectedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? ResolvedAtUtc { get; set; }
    }
}

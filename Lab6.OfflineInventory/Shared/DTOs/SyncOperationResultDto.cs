namespace Lab6.Shared.DTOs
{
    public class SyncOperationResultDto
    {
        public string OperationId { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public ProductDto? UpdatedProduct { get; set; }
        public ConflictDto? Conflict { get; set; }
    }
}

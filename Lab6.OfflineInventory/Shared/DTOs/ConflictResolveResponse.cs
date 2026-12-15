namespace Lab6.Shared.DTOs
{
    public class ConflictResolveResponse
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public ProductDto? UpdatedProduct { get; set; }
        public ConflictDto? ResolvedConflict { get; set; }
    }
}

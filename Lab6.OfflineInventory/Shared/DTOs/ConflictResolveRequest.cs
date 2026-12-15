namespace Lab6.Shared.DTOs
{
    public class ConflictResolveRequest
    {
        public string ConflictId { get; set; } = string.Empty;
        public string BranchId { get; set; } = string.Empty;
        public string Choice { get; set; } = string.Empty;
    }
}

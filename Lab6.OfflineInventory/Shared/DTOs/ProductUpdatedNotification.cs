namespace Lab6.Shared.DTOs
{
    public class ProductUpdatedNotification
    {
        public ProductDto Product { get; set; } = new();
        public string SourceBranchId { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public TransactionRecordDto? Transaction { get; set; }
    }
}

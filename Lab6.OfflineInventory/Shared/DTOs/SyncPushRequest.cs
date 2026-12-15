namespace Lab6.Shared.DTOs
{
    public class SyncPushRequest
    {
        public string BranchId { get; set; } = string.Empty;
        public List<InventoryOperationDto> Operations { get; set; } = [];
    }
}

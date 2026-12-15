namespace Lab6.Shared.DTOs
{
    public class SyncSnapshotResponse
    {
        public List<ProductDto> Products { get; set; } = [];
        public List<TransactionRecordDto> RecentTransactions { get; set; } = [];
        public List<ConflictDto> Conflicts { get; set; } = [];
        public int TotalBranchTransactions { get; set; }
        public DateTime ServerTimeUtc { get; set; } = DateTime.UtcNow;
    }
}

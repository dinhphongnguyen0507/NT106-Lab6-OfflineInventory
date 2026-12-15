namespace Client.Data
{
    public class LocalProductView
    {
        public string Sku { get; set; } = string.Empty;
        public string ServerName { get; set; } = string.Empty;
        public string EffectiveName { get; set; } = string.Empty;
        public int ServerQuantity { get; set; }
        public int PendingDelta { get; set; }
        public int EffectiveQuantity { get; set; }
        public int NameVersion { get; set; }
        public int StockVersion { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }
}

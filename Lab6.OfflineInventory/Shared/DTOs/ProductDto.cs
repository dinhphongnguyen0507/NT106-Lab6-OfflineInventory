namespace Lab6.Shared.DTOs
{
    public class ProductDto
    {
        public string Sku { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int Quantity { get; set; }
        public int NameVersion { get; set; } = 1;
        public int StockVersion { get; set; } = 1;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}

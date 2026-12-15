namespace Client.Data
{
    public class ClientSessionConfig
    {
        public string ServerIp { get; set; } = "127.0.0.1";
        public int ServerPort { get; set; } = 5000;
        public string BranchId { get; set; } = string.Empty;
        public string BranchName { get; set; } = string.Empty;
        public DateTime LastSavedAtUtc { get; set; } = DateTime.UtcNow;
    }
}

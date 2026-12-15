
namespace Lab6.Shared.Protocol
{
    public static class MessageTypes
    {
        // Client dang ky chi nhanh
        public const string RegisterBranch = "REGISTER_BRANCH";

        // Server phan hoi dang ky chi nhanh
        public const string RegisterBranchResponse = "REGISTER_BRANCH_RESPONSE";

        // Client gui cac giao dich dang cho dong bo
        public const string SyncPush = "SYNC_PUSH";

        // Server tra ket qua dong bo
        public const string SyncPushResult = "SYNC_PUSH_RESULT";

        // Client yeu cau tai du lieu moi
        public const string SyncPull = "SYNC_PULL";

        // Server gui du lieu kho
        public const string SyncSnapshot = "SYNC_SNAPSHOT";

        // Thong bao xung dot du lieu
        public const string Conflict = "CONFLICT";

        // Heartbeat kiem tra ket noi
        public const string Heartbeat = "HEARTBEAT";
        public const string HeartbeatAck = "HEARTBEAT_ACK";

        // Server broadcast cap nhat kho theo thoi gian thuc
        public const string ProductUpdated = "PRODUCT_UPDATED";

        // Client gui lua chon xu ly xung dot
        public const string ConflictResolve = "CONFLICT_RESOLVE";
        public const string ConflictResolveResponse = "CONFLICT_RESOLVE_RESPONSE";
    }
}

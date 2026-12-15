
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
    }
}

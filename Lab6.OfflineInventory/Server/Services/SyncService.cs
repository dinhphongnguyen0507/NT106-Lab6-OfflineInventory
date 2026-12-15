using Lab6.Server.Repositories;
using Lab6.Shared.DTOs;

namespace Lab6.Server.Services
{
    public class SyncService
    {
        private readonly InventoryRepository _repository;

        public SyncService()
            : this(new InventoryRepository())
        {
        }

        public SyncService(InventoryRepository repository)
        {
            _repository = repository;
        }

        public SyncSnapshotResponse GetSnapshot(string branchId)
        {
            return new SyncSnapshotResponse
            {
                Products = _repository.GetAllProducts(),
                RecentTransactions = _repository.GetRecentTransactions(200),
                Conflicts = _repository.GetConflicts(),
                TotalBranchTransactions = _repository.CountTransactionsByBranch(branchId),
                ServerTimeUtc = DateTime.UtcNow
            };
        }

        public (SyncPushResultResponse Response, List<ProductUpdatedNotification> Broadcasts) ProcessSyncPush(
            SyncPushRequest request)
        {
            var response = new SyncPushResultResponse();
            var broadcasts = new List<ProductUpdatedNotification>();

            if (request is null || request.Operations is null || request.Operations.Count == 0)
            {
                return (response, broadcasts);
            }

            foreach (InventoryOperationDto op in request.Operations)
            {
                if (string.IsNullOrWhiteSpace(op.BranchId) && !string.IsNullOrWhiteSpace(request.BranchId))
                {
                    op.BranchId = request.BranchId;
                }

                (SyncOperationResultDto result, TransactionRecordDto? txRecord) = _repository.ApplyOperation(op);
                response.Results.Add(result);

                if (result.Status == SyncResultStatus.Applied && result.UpdatedProduct is not null)
                {
                    broadcasts.Add(new ProductUpdatedNotification
                    {
                        Product = result.UpdatedProduct,
                        SourceBranchId = op.BranchId,
                        Reason = op.OperationType,
                        Transaction = txRecord
                    });
                }
            }

            return (response, broadcasts);
        }

        public (ConflictResolveResponse Response, ProductUpdatedNotification? Broadcast) ResolveConflict(
            ConflictResolveRequest request)
        {
            (ConflictResolveResponse response, TransactionRecordDto? auditTx) = _repository.ResolveConflict(request);

            ProductUpdatedNotification? broadcast = null;
            if (response.Success && response.UpdatedProduct is not null)
            {
                broadcast = new ProductUpdatedNotification
                {
                    Product = response.UpdatedProduct,
                    SourceBranchId = string.IsNullOrWhiteSpace(request.BranchId) ? "SERVER" : request.BranchId.Trim(),
                    Reason = "CONFLICT_RESOLVED",
                    Transaction = auditTx
                };
            }

            return (response, broadcast);
        }
    }
}

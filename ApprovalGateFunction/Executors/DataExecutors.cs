using ApprovalGateFunction.Models;
using ApprovalGateFunction.Services;
using Microsoft.Azure.Cosmos;

namespace ApprovalGateFunction.Executors
{
    /// <summary>
    /// DataDelete: 許可リストのコンテナから、指定カテゴリ（パーティション）のデータを削除する（高リスク）
    /// operationParams: { "targetContainer": "DemoRecords", "category": "..." }
    /// </summary>
    public class DataDeleteExecutor : IActionExecutor
    {
        private const int MaxItems = 1000;
        private readonly TargetDataContainers _containers;

        public DataDeleteExecutor(TargetDataContainers containers) => _containers = containers;

        public string Action => "DataDelete";

        public string? Validate(Dictionary<string, object> operationParams) =>
            ValidateTarget(_containers, operationParams);

        public async Task<Dictionary<string, object>> ExecuteAsync(ApprovalRequest request, CancellationToken cancellationToken)
        {
            var containerName = OperationParams.GetString(request.OperationParams, "targetContainer")!;
            var category = OperationParams.GetString(request.OperationParams, "category")!;
            var container = _containers.Get(containerName);
            var partitionKey = new PartitionKey(category);

            var ids = new List<string>();
            using (var iterator = container.GetItemQueryIterator<IdOnly>(
                new QueryDefinition("SELECT c.id FROM c"),
                requestOptions: new QueryRequestOptions { PartitionKey = partitionKey, MaxItemCount = MaxItems }))
            {
                while (iterator.HasMoreResults && ids.Count <= MaxItems)
                {
                    ids.AddRange((await iterator.ReadNextAsync(cancellationToken)).Select(i => i.id));
                }
            }

            if (ids.Count > MaxItems)
                throw new InvalidOperationException($"Too many items ({ids.Count}+). Max {MaxItems} per request.");

            foreach (var id in ids)
            {
                await container.DeleteItemAsync<object>(id, partitionKey, cancellationToken: cancellationToken);
            }

            return new Dictionary<string, object>
            {
                ["targetContainer"] = containerName,
                ["category"] = category,
                ["deletedCount"] = ids.Count
            };
        }

        internal static string? ValidateTarget(TargetDataContainers containers, Dictionary<string, object> operationParams)
        {
            if (!containers.IsAllowed(OperationParams.GetString(operationParams, "targetContainer")))
                return "operationParams.targetContainer is missing or not allowed";
            if (string.IsNullOrWhiteSpace(OperationParams.GetString(operationParams, "category")))
                return "operationParams.category is required";
            return null;
        }

        private record IdOnly(string id);
    }

    /// <summary>
    /// InfoRead: 許可リストのコンテナで、指定カテゴリのデータ件数を返す（低リスク・読み取りのみ）
    /// operationParams: { "targetContainer": "DemoRecords", "category": "..." }
    /// </summary>
    public class InfoReadExecutor : IActionExecutor
    {
        private readonly TargetDataContainers _containers;

        public InfoReadExecutor(TargetDataContainers containers) => _containers = containers;

        public string Action => "InfoRead";

        public string? Validate(Dictionary<string, object> operationParams) =>
            DataDeleteExecutor.ValidateTarget(_containers, operationParams);

        public async Task<Dictionary<string, object>> ExecuteAsync(ApprovalRequest request, CancellationToken cancellationToken)
        {
            var containerName = OperationParams.GetString(request.OperationParams, "targetContainer")!;
            var category = OperationParams.GetString(request.OperationParams, "category")!;
            var container = _containers.Get(containerName);

            using var iterator = container.GetItemQueryIterator<long>(
                new QueryDefinition("SELECT VALUE COUNT(1) FROM c"),
                requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(category) });
            long count = 0;
            while (iterator.HasMoreResults)
            {
                count += (await iterator.ReadNextAsync(cancellationToken)).Sum();
            }

            return new Dictionary<string, object>
            {
                ["targetContainer"] = containerName,
                ["category"] = category,
                ["count"] = count
            };
        }
    }
}

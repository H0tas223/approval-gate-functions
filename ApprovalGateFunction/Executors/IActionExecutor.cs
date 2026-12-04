using ApprovalGateFunction.Models;
using Microsoft.Azure.Cosmos;

namespace ApprovalGateFunction.Executors
{
    /// <summary>
    /// 承認済み操作の実行処理。ここに登録された action だけがゲートで受け付けられる（許可リスト）。
    /// 実行は Functions のマネージド ID で行い、エージェントには実行先の権限を持たせない。
    /// </summary>
    public interface IActionExecutor
    {
        string Action { get; }

        /// <summary>受付時にパラメータを検証する。問題があればエラーメッセージ、なければ null</summary>
        string? Validate(Dictionary<string, object> operationParams);

        Task<Dictionary<string, object>> ExecuteAsync(ApprovalRequest request, CancellationToken cancellationToken);
    }

    /// <summary>
    /// 操作対象にできる Cosmos DB コンテナの許可リスト（App Setting: EXECUTOR_ALLOWED_CONTAINERS、カンマ区切り）
    /// </summary>
    public class TargetDataContainers
    {
        private readonly Database _database;
        private readonly HashSet<string> _allowed;

        public TargetDataContainers(CosmosClient client, string databaseId, string? allowedContainers)
        {
            _database = client.GetDatabase(databaseId);
            _allowed = new HashSet<string>(
                (allowedContainers ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                StringComparer.Ordinal);
        }

        public bool IsAllowed(string? containerName) => containerName != null && _allowed.Contains(containerName);

        public Container Get(string containerName) =>
            IsAllowed(containerName)
                ? _database.GetContainer(containerName)
                : throw new InvalidOperationException($"Container is not allowed: {containerName}");
    }
}

using System.Text.Json;
using Azure.Identity;
using Azure.Storage.Queues;

namespace ApprovalGateFunction.Services
{
    /// <summary>
    /// 承認済み操作の実行キュー（ExecuteApprovedAction が処理する）
    /// </summary>
    public interface IExecutionQueue
    {
        Task EnqueueAsync(string requestId, string agentId);
    }

    public class ExecutionQueue : IExecutionQueue
    {
        public const string QueueName = "approval-execution";

        // Functions のキュートリガーは既定で Base64 エンコードを想定
        private static readonly QueueClientOptions Options = new() { MessageEncoding = QueueMessageEncoding.Base64 };

        private readonly QueueClient _queue;

        private ExecutionQueue(QueueClient queue)
        {
            _queue = queue;
        }

        /// <summary>
        /// キュー トリガーと同じ接続設定（AzureWebJobsStorage）から作る。
        /// Azure（共有キー無効）: AzureWebJobsStorage__queueServiceUri または __accountName ＋ マネージド ID
        /// ローカル: AzureWebJobsStorage の接続文字列（例: UseDevelopmentStorage=true）
        /// </summary>
        public static ExecutionQueue FromEnvironment()
        {
            var connectionString = Environment.GetEnvironmentVariable("AzureWebJobsStorage");
            if (!string.IsNullOrEmpty(connectionString))
            {
                return new ExecutionQueue(new QueueClient(connectionString, QueueName, Options));
            }

            var serviceUri = Environment.GetEnvironmentVariable("AzureWebJobsStorage__queueServiceUri");
            if (string.IsNullOrEmpty(serviceUri))
            {
                var accountName = Environment.GetEnvironmentVariable("AzureWebJobsStorage__accountName")
                    ?? throw new InvalidOperationException(
                        "AzureWebJobsStorage, AzureWebJobsStorage__queueServiceUri or AzureWebJobsStorage__accountName must be set.");
                serviceUri = $"https://{accountName}.queue.core.windows.net";
            }

            var queueUri = new Uri($"{serviceUri.TrimEnd('/')}/{QueueName}");
            return new ExecutionQueue(new QueueClient(queueUri, new DefaultAzureCredential(), Options));
        }

        public async Task EnqueueAsync(string requestId, string agentId)
        {
            await _queue.CreateIfNotExistsAsync();
            await _queue.SendMessageAsync(JsonSerializer.Serialize(new ExecutionMessage(requestId, agentId)));
        }
    }

    public record ExecutionMessage(string RequestId, string AgentId);
}

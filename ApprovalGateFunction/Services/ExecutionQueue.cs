using System.Text.Json;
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

        private readonly QueueClient _queue;

        public ExecutionQueue(string storageConnectionString)
        {
            // Functions のキュートリガーは既定で Base64 エンコードを想定
            _queue = new QueueClient(storageConnectionString, QueueName,
                new QueueClientOptions { MessageEncoding = QueueMessageEncoding.Base64 });
        }

        public async Task EnqueueAsync(string requestId, string agentId)
        {
            await _queue.CreateIfNotExistsAsync();
            await _queue.SendMessageAsync(JsonSerializer.Serialize(new ExecutionMessage(requestId, agentId)));
        }
    }

    public record ExecutionMessage(string RequestId, string AgentId);
}

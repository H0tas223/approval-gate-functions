using System.Text.Json;
using ApprovalGateFunction.Executors;
using ApprovalGateFunction.Models;
using ApprovalGateFunction.Services;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace ApprovalGateFunction.Functions
{
    /// <summary>
    /// 承認済み操作の代理実行。実行直前に「承認済み・期限内・内容が承認時と同一」を再確認し、
    /// ETag による楽観的同時実行制御で 1 回だけ実行する。
    /// </summary>
    public class ExecuteApprovedAction
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        private readonly ICosmosDbStateManager _stateManager;
        private readonly Dictionary<string, IActionExecutor> _executors;
        private readonly IGateTracer _tracer;
        private readonly ILogger<ExecuteApprovedAction> _logger;

        public ExecuteApprovedAction(
            ICosmosDbStateManager stateManager,
            IEnumerable<IActionExecutor> executors,
            IGateTracer tracer,
            ILogger<ExecuteApprovedAction> logger)
        {
            _stateManager = stateManager;
            _executors = executors.ToDictionary(e => e.Action, StringComparer.Ordinal);
            _tracer = tracer;
            _logger = logger;
        }

        [Function("ExecuteApprovedAction")]
        public async Task Run(
            [QueueTrigger(ExecutionQueue.QueueName, Connection = "AzureWebJobsStorage")] string message,
            CancellationToken cancellationToken)
        {
            var msg = JsonSerializer.Deserialize<ExecutionMessage>(message, JsonOptions)
                ?? throw new InvalidOperationException("Invalid execution message");

            var request = await _stateManager.GetApprovalRequestAsync(msg.RequestId, msg.AgentId);
            if (request == null)
            {
                _logger.LogWarning("Execution skipped: request {RequestId} not found", msg.RequestId);
                return;
            }

            // 重複メッセージ・再試行時は何もしない（Approved 以外は実行対象外）
            if (request.Status != "Approved")
            {
                _logger.LogWarning("Execution skipped: request {RequestId} is {Status}", request.RequestId, request.Status);
                return;
            }

            // ここから先のログと Cosmos DB の操作は、依頼時と同じトレースに記録する
            using var operation = _tracer.StartLinkedOperation("ExecuteApprovedAction", request);
            await ExecuteAsync(request, operation, cancellationToken);
        }

        private async Task ExecuteAsync(ApprovalRequest request, GateOperation? operation, CancellationToken cancellationToken)
        {
            _logger.LogInformation("Executing approved request {RequestId} action={Action} agent={AgentId}",
                request.RequestId, request.Action, request.AgentId);

            var rejectReason =
                DateTime.UtcNow > request.ExpiresAt ? "Approval expired before execution"
                : OperationParams.ComputeHash(request.Action, request.OperationParams) != request.ParamsHash
                    ? "Operation content does not match the approved content (hash mismatch)"
                : !_executors.ContainsKey(request.Action) ? $"No executor registered for action: {request.Action}"
                : null;

            if (rejectReason != null)
            {
                Finalize(request, "ExecutionFailed", new Dictionary<string, object> { ["error"] = rejectReason });
                await SaveFinalAsync(request, operation);
                return;
            }

            // Executing に遷移できた処理だけが実行する（二重実行防止）
            request.Status = "Executing";
            request.AuditLog.Add(new AuditEntry { Timestamp = DateTime.UtcNow, Action = "Executing", Detail = "Execution started by approval gate" });
            if (!await _stateManager.TryReplaceApprovalRequestAsync(request))
            {
                _logger.LogWarning("Execution skipped: request {RequestId} was updated concurrently", request.RequestId);
                operation?.Complete("SkippedConcurrent", success: true);
                return;
            }

            try
            {
                var result = await _executors[request.Action].ExecuteAsync(request, cancellationToken);
                Finalize(request, "Executed", result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Execution failed for request {RequestId}", request.RequestId);
                Finalize(request, "ExecutionFailed", new Dictionary<string, object> { ["error"] = ex.Message });
            }

            await SaveFinalAsync(request, operation);
        }

        private static void Finalize(ApprovalRequest request, string status, Dictionary<string, object> result)
        {
            var now = DateTime.UtcNow;
            request.Status = status;
            request.ExecutedAt = now;
            request.ExecutionResult = result;
            request.AuditLog.Add(new AuditEntry
            {
                Timestamp = now,
                Action = status,
                Detail = string.Join(", ", result.Select(kv => $"{kv.Key}={kv.Value}"))
            });
        }

        private async Task SaveFinalAsync(ApprovalRequest request, GateOperation? operation)
        {
            if (!await _stateManager.TryReplaceApprovalRequestAsync(request))
            {
                _logger.LogError("Failed to record final status {Status} for request {RequestId} (concurrent update)",
                    request.Status, request.RequestId);
                operation?.Complete($"{request.Status}NotRecorded", success: false);
            }
            else
            {
                _logger.LogInformation("Request {RequestId} finished with {Status}", request.RequestId, request.Status);
                operation?.Complete(request.Status, success: request.Status == "Executed");
            }
        }
    }
}

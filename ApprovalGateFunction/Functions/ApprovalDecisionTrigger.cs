using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using System.Net;
using ApprovalGateFunction.Services;
using ApprovalGateFunction.Models;

namespace ApprovalGateFunction.Functions
{
    /// <summary>
    /// Logic Apps から承認結果（Teams での承認／却下／期限切れ）を受け取り、Cosmos DB の状態を更新する
    /// </summary>
    public class ApprovalDecisionTrigger
    {
        private static readonly HashSet<string> AllowedDecisions = new(StringComparer.OrdinalIgnoreCase)
        {
            "Approved", "Rejected", "Expired"
        };

        private readonly ICosmosDbStateManager _stateManager;
        private readonly IExecutionQueue _executionQueue;
        private readonly IGateTracer _tracer;
        private readonly ILogger<ApprovalDecisionTrigger> _logger;

        public ApprovalDecisionTrigger(ICosmosDbStateManager stateManager, IExecutionQueue executionQueue, IGateTracer tracer, ILogger<ApprovalDecisionTrigger> logger)
        {
            _stateManager = stateManager;
            _executionQueue = executionQueue;
            _tracer = tracer;
            _logger = logger;
        }

        [Function("ApprovalDecision")]
        public async Task<HttpResponseData> Run(
            [HttpTrigger(AuthorizationLevel.Function, "post", Route = "approval/decision")]
            HttpRequestData req)
        {
            var dto = await req.ReadFromJsonAsync<ApprovalDecisionDto>();
            if (dto == null || string.IsNullOrEmpty(dto.RequestId) || string.IsNullOrEmpty(dto.AgentId)
                || !AllowedDecisions.Contains(dto.Decision))
            {
                return await JsonAsync(req, HttpStatusCode.BadRequest,
                    new { error = "requestId, agentId and decision (Approved|Rejected|Expired) are required" });
            }

            var request = await _stateManager.GetApprovalRequestAsync(dto.RequestId, dto.AgentId);
            if (request == null)
            {
                return await JsonAsync(req, HttpStatusCode.NotFound, new { error = $"Request not found: {dto.RequestId}" });
            }

            // 承認結果の記録と実行キューへの投入は、依頼時と同じトレースに記録する
            using var operation = _tracer.StartLinkedOperation("ApprovalDecision", request);

            // 確定済みの要求は上書きしない（二重応答・期限切れ後の応答を防止）
            if (!string.Equals(request.Status, "Pending", StringComparison.OrdinalIgnoreCase))
            {
                operation?.Complete("AlreadyFinalized", success: false);
                return await JsonAsync(req, HttpStatusCode.Conflict,
                    new { error = $"Request already finalized: {request.Status}", requestId = request.RequestId });
            }

            var decision = AllowedDecisions.First(d => d.Equals(dto.Decision, StringComparison.OrdinalIgnoreCase));
            var now = DateTime.UtcNow;
            request.Status = decision;
            request.ApproverEmail = dto.Approver;
            request.ApprovedAt = now;
            request.AuditLog.Add(new AuditEntry
            {
                Timestamp = now,
                Action = decision,
                Detail = $"By: {dto.Approver ?? "N/A"} | Comment: {dto.Comment ?? ""}"
            });

            // 同時に別の応答（期限切れ等）が確定していた場合は上書きしない
            if (!await _stateManager.TryReplaceApprovalRequestAsync(request))
            {
                operation?.Complete("ConcurrentUpdate", success: false);
                return await JsonAsync(req, HttpStatusCode.Conflict,
                    new { error = "Request was updated concurrently", requestId = request.RequestId });
            }
            _logger.LogInformation("Approval request {RequestId} finalized as {Decision} by {Approver}",
                request.RequestId, decision, dto.Approver);

            // 承認された操作はゲートが代理実行する
            if (decision == "Approved")
            {
                await _executionQueue.EnqueueAsync(request.RequestId, request.AgentId);
            }
            operation?.Complete(decision, success: true);

            return await JsonAsync(req, HttpStatusCode.OK,
                new { requestId = request.RequestId, status = request.Status, approver = request.ApproverEmail });
        }

        private static async Task<HttpResponseData> JsonAsync(HttpRequestData req, HttpStatusCode status, object body)
        {
            var response = req.CreateResponse();
            await response.WriteAsJsonAsync(body);
            response.StatusCode = status;
            return response;
        }
    }

    public class ApprovalDecisionDto
    {
        public string RequestId { get; set; } = string.Empty;
        public string AgentId { get; set; } = string.Empty;
        public string Decision { get; set; } = string.Empty;
        public string? Approver { get; set; }
        public string? Comment { get; set; }
    }
}

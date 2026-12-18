using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using System.Net;
using ApprovalGateFunction.Services;
using ApprovalGateFunction.Models;
using ApprovalGateFunction.Executors;
using System.Text.Json;

namespace ApprovalGateFunction.Functions
{
    public class ApprovalRequestTrigger
    {
        private readonly IRiskAssessmentEngine _riskAssessment;
        private readonly ICosmosDbStateManager _stateManager;
        private readonly ILogicAppsClient _logicAppsClient;
        private readonly IExecutionQueue _executionQueue;
        private readonly Dictionary<string, IActionExecutor> _executors;
        private readonly ILogger<ApprovalRequestTrigger> _logger;

        public ApprovalRequestTrigger(
            IRiskAssessmentEngine riskAssessment,
            ICosmosDbStateManager stateManager,
            ILogicAppsClient logicAppsClient,
            IExecutionQueue executionQueue,
            IEnumerable<IActionExecutor> executors,
            ILogger<ApprovalRequestTrigger> logger)
        {
            _riskAssessment = riskAssessment;
            _stateManager = stateManager;
            _logicAppsClient = logicAppsClient;
            _executionQueue = executionQueue;
            _executors = executors.ToDictionary(e => e.Action, StringComparer.Ordinal);
            _logger = logger;
        }

        [Function("ApprovalRequest")]
        public async Task<HttpResponseData> Run(
            // APIM 経由のみを想定（APIM が専用の Function キーを付与する）
            [HttpTrigger(AuthorizationLevel.Function, "post", Route = "approval/request")]
            HttpRequestData req,
            FunctionContext context)
        {
            _logger.LogInformation("Received approval request");

            try
            {
                // リクエストボディをパース
                var requestBody = await req.ReadFromJsonAsync<ApprovalRequestDto>();
                if (requestBody == null || string.IsNullOrEmpty(requestBody.AgentId) || string.IsNullOrEmpty(requestBody.Action))
                {
                    return await ErrorAsync(req, HttpStatusCode.BadRequest, "agentId and action are required");
                }

                // 許可リスト: 実行処理（Executor）が登録された操作だけを受け付ける
                if (!_executors.TryGetValue(requestBody.Action, out var executor))
                {
                    return await ErrorAsync(req, HttpStatusCode.BadRequest, $"Action is not allowed: {requestBody.Action}");
                }

                var operationParams = OperationParams.Normalize(requestBody.OperationParams);
                var validationError = executor.Validate(operationParams);
                if (validationError != null)
                {
                    return await ErrorAsync(req, HttpStatusCode.BadRequest, validationError);
                }

                // リスク判定
                var assessment = await _riskAssessment.EvaluateAsync(
                    requestBody.Action,
                    operationParams
                );

                // 承認要求ドキュメント作成
                var approvalRequest = new ApprovalRequest
                {
                    RequestId = Guid.NewGuid().ToString(),
                    AgentId = requestBody.AgentId,
                    Action = requestBody.Action,
                    RiskLevel = assessment.RiskLevel,
                    ParamsHash = OperationParams.ComputeHash(requestBody.Action, operationParams),
                    CorrelationId = Header(req, "X-Correlation-ID"),
                    ApimSubscriptionName = Header(req, "X-Apim-Subscription-Name"),
                    TraceParent = Header(req, "traceparent"),
                    OperationParams = operationParams,
                    Status = assessment.RequiresApproval ? "Pending" : "Approved",
                    CreatedAt = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow.AddDays(1),
                    ApproverGroup = GetApproverGroup(assessment.RiskLevel),
                    AuditLog = new List<AuditEntry>
                    {
                        new AuditEntry
                        {
                            Timestamp = DateTime.UtcNow,
                            Action = "Created",
                            Detail = $"Request created with risk level: {assessment.RiskLevel}"
                        }
                    }
                };

                // Cosmos DB に保存
                await _stateManager.SaveApprovalRequestAsync(approvalRequest);
                _logger.LogInformation(
                    "Approval request saved: {RequestId} agent={AgentId} action={Action} risk={RiskLevel} correlationId={CorrelationId} traceparent={TraceParent}",
                    approvalRequest.RequestId, approvalRequest.AgentId, approvalRequest.Action, approvalRequest.RiskLevel,
                    approvalRequest.CorrelationId, approvalRequest.TraceParent);

                // 承認が必要 → Logic Apps（Teams 承認）、不要（Low）→ そのまま実行キューへ
                if (assessment.RequiresApproval)
                {
                    await _logicAppsClient.TriggerApprovalWorkflowAsync(approvalRequest);
                    _logger.LogInformation($"Approval workflow triggered for request: {approvalRequest.RequestId}");
                }
                else
                {
                    await _executionQueue.EnqueueAsync(approvalRequest.RequestId, approvalRequest.AgentId);
                    _logger.LogInformation($"Auto-approved request queued for execution: {approvalRequest.RequestId}");
                }

                // レスポンス作成
                var response = req.CreateResponse();
                await response.WriteAsJsonAsync(new
                {
                    requestId = approvalRequest.RequestId,
                    status = approvalRequest.Status,
                    riskLevel = approvalRequest.RiskLevel,
                    requiresApproval = assessment.RequiresApproval,
                    message = assessment.RequiresApproval 
                        ? "Request pending approval. The gate will execute the operation after approval."
                        : "Request approved automatically and queued for execution.",
                    statusPath = $"/approval/status/{approvalRequest.RequestId}?agentId={Uri.EscapeDataString(approvalRequest.AgentId)}",
                    correlationId = approvalRequest.CorrelationId
                });
                // Worker 2.x の WriteAsJsonAsync は状態コードを引数に取らないため、書き込み後に設定する
                response.StatusCode = HttpStatusCode.Accepted;

                return response;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing approval request");
                return await ErrorAsync(req, HttpStatusCode.InternalServerError, ex.Message);
            }
        }

        private static string? Header(HttpRequestData req, string name) =>
            req.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

        private static async Task<HttpResponseData> ErrorAsync(HttpRequestData req, HttpStatusCode status, string message)
        {
            var response = req.CreateResponse();
            await response.WriteAsJsonAsync(new { error = message });
            response.StatusCode = status;
            return response;
        }

        private string GetApproverGroup(string riskLevel) =>
            riskLevel switch
            {
                "High" => "DataGovernanceTeam",
                "Medium" => "ITSecurityTeam",
                _ => "DevOpsTeam"
            };
    }

    public class ApprovalRequestDto
    {
        public string AgentId { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
        public Dictionary<string, object> OperationParams { get; set; } = new();
    }
}

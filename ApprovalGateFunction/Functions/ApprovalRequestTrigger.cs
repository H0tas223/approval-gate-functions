using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using System.Net;
using ApprovalGateFunction.Services;
using ApprovalGateFunction.Models;
using System.Text.Json;

namespace ApprovalGateFunction.Functions
{
    public class ApprovalRequestTrigger
    {
        private readonly IRiskAssessmentEngine _riskAssessment;
        private readonly ICosmosDbStateManager _stateManager;
        private readonly ILogicAppsClient _logicAppsClient;
        private readonly ILogger<ApprovalRequestTrigger> _logger;

        public ApprovalRequestTrigger(
            IRiskAssessmentEngine riskAssessment,
            ICosmosDbStateManager stateManager,
            ILogicAppsClient logicAppsClient,
            ILogger<ApprovalRequestTrigger> logger)
        {
            _riskAssessment = riskAssessment;
            _stateManager = stateManager;
            _logicAppsClient = logicAppsClient;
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
                if (requestBody == null)
                {
                    return req.CreateResponse(HttpStatusCode.BadRequest);
                }

                // リスク判定
                var assessment = await _riskAssessment.EvaluateAsync(
                    requestBody.Action,
                    requestBody.OperationParams
                );

                // 承認要求ドキュメント作成
                var approvalRequest = new ApprovalRequest
                {
                    RequestId = Guid.NewGuid().ToString(),
                    AgentId = requestBody.AgentId,
                    Action = requestBody.Action,
                    RiskLevel = assessment.RiskLevel,
                    OperationParams = requestBody.OperationParams,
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
                _logger.LogInformation($"Approval request saved: {approvalRequest.RequestId}");

                // 高リスク → Logic Apps トリガー
                if (assessment.RequiresApproval)
                {
                    await _logicAppsClient.TriggerApprovalWorkflowAsync(approvalRequest);
                    _logger.LogInformation($"Approval workflow triggered for request: {approvalRequest.RequestId}");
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
                        ? "Request pending approval" 
                        : "Request approved automatically"
                }, HttpStatusCode.Accepted);

                return response;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing approval request");
                var response = req.CreateResponse();
                await response.WriteAsJsonAsync(new { error = ex.Message }, HttpStatusCode.InternalServerError);
                return response;
            }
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

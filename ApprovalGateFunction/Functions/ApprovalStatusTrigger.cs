using System.Net;
using ApprovalGateFunction.Services;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;

namespace ApprovalGateFunction.Functions
{
    /// <summary>
    /// 承認要求の状態と実行結果を返す（APIM 経由: GET /approval/status/{requestId}?agentId=...）
    /// </summary>
    public class ApprovalStatusTrigger
    {
        private readonly ICosmosDbStateManager _stateManager;

        public ApprovalStatusTrigger(ICosmosDbStateManager stateManager) => _stateManager = stateManager;

        [Function("ApprovalStatus")]
        public async Task<HttpResponseData> Run(
            [HttpTrigger(AuthorizationLevel.Function, "get", Route = "approval/status/{requestId}")]
            HttpRequestData req,
            string requestId)
        {
            var agentId = System.Web.HttpUtility.ParseQueryString(req.Url.Query)["agentId"];
            var response = req.CreateResponse();

            if (string.IsNullOrEmpty(agentId))
            {
                await response.WriteAsJsonAsync(new { error = "agentId query parameter is required" });
                response.StatusCode = HttpStatusCode.BadRequest;
                return response;
            }

            var request = await _stateManager.GetApprovalRequestAsync(requestId, agentId);
            if (request == null)
            {
                await response.WriteAsJsonAsync(new { error = $"Request not found: {requestId}" });
                response.StatusCode = HttpStatusCode.NotFound;
                return response;
            }

            await response.WriteAsJsonAsync(new
            {
                requestId = request.RequestId,
                agentId = request.AgentId,
                action = request.Action,
                riskLevel = request.RiskLevel,
                status = request.Status,
                approver = request.ApproverEmail,
                approvedAt = request.ApprovedAt,
                executedAt = request.ExecutedAt,
                executionResult = request.ExecutionResult,
                correlationId = request.CorrelationId,
                auditLog = request.AuditLog
            });
            response.StatusCode = HttpStatusCode.OK;
            return response;
        }
    }
}

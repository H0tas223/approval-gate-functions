using ApprovalGateFunction.Models;
using System.Text.Json;

namespace ApprovalGateFunction.Services
{
    /// <summary>
    /// Logic Apps トリガークライアント
    /// Functions から Logic Apps ワークフローをトリガー
    /// </summary>
    public interface ILogicAppsClient
    {
        Task TriggerApprovalWorkflowAsync(ApprovalRequest approvalRequest);
    }

    public class LogicAppsClient : ILogicAppsClient
    {
        private readonly string _logicAppsUrl;
        private readonly HttpClient _httpClient;

        public LogicAppsClient(string logicAppsUrl, IHttpClientFactory httpClientFactory)
        {
            _logicAppsUrl = logicAppsUrl;
            _httpClient = httpClientFactory.CreateClient();
        }

        public async Task TriggerApprovalWorkflowAsync(ApprovalRequest approvalRequest)
        {
            try
            {
                var payload = new
                {
                    requestId = approvalRequest.RequestId,
                    agentId = approvalRequest.AgentId,
                    action = approvalRequest.Action,
                    riskLevel = approvalRequest.RiskLevel,
                    approverGroup = approvalRequest.ApproverGroup,
                    operationParams = approvalRequest.OperationParams,
                    createdAt = approvalRequest.CreatedAt,
                    expiresAt = approvalRequest.ExpiresAt
                };

                var content = new StringContent(
                    JsonSerializer.Serialize(payload),
                    System.Text.Encoding.UTF8,
                    "application/json"
                );

                var response = await _httpClient.PostAsync(_logicAppsUrl, content);
                response.EnsureSuccessStatusCode();
            }
            catch (HttpRequestException ex)
            {
                // Logic Apps が利用できない場合、ログを記録して続行
                // （生産環境では Cosmos DB に「pending」状態で保持し、定期的に再試行）
                Console.WriteLine($"Failed to trigger Logic Apps: {ex.Message}");
                throw;
            }
        }
    }
}

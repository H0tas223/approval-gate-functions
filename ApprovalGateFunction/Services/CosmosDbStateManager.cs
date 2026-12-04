using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using ApprovalGateFunction.Models;

namespace ApprovalGateFunction.Services
{
    /// <summary>
    /// Cosmos DB 状態管理
    /// 承認要求の CRUD 操作を担当
    /// </summary>
    public interface ICosmosDbStateManager
    {
        Task SaveApprovalRequestAsync(ApprovalRequest request);
        Task<ApprovalRequest?> GetApprovalRequestAsync(string requestId, string agentId);
        Task UpdateApprovalRequestAsync(string requestId, string agentId, ApprovalRequest request);
        /// <summary>request.ETag が一致する場合のみ置換する。他の処理が先に更新していた場合は false</summary>
        Task<bool> TryReplaceApprovalRequestAsync(ApprovalRequest request);
        Task DeleteApprovalRequestAsync(string requestId, string agentId);
    }

    public class CosmosDbStateManager : ICosmosDbStateManager
    {
        private readonly CosmosClient _client;
        private readonly Container _container;
        private readonly ILogger<CosmosDbStateManager>? _logger;

        public CosmosDbStateManager(CosmosClient client, string databaseId, string containerId)
        {
            _client = client;
            var database = _client.GetDatabase(databaseId);
            _container = database.GetContainer(containerId);
        }

        public async Task SaveApprovalRequestAsync(ApprovalRequest request)
        {
            try
            {
                // Cosmos DB に INSERT
                // Partition Key: /agentId
                await _container.CreateItemAsync(
                    item: request,
                    partitionKey: new PartitionKey(request.AgentId)
                );

                _logger?.LogInformation($"Saved approval request: {request.RequestId}");
            }
            catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Conflict)
            {
                // 既存の要求がある場合
                _logger?.LogWarning($"Approval request already exists: {request.RequestId}");
                throw;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, $"Error saving approval request: {request.RequestId}");
                throw;
            }
        }

        public async Task<ApprovalRequest?> GetApprovalRequestAsync(string requestId, string agentId)
        {
            try
            {
                var response = await _container.ReadItemAsync<ApprovalRequest>(
                    id: requestId,
                    partitionKey: new PartitionKey(agentId)
                );

                response.Resource.ETag = response.ETag;
                return response.Resource;
            }
            catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                _logger?.LogWarning($"Approval request not found: {requestId}");
                return null;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, $"Error retrieving approval request: {requestId}");
                throw;
            }
        }

        public async Task<bool> TryReplaceApprovalRequestAsync(ApprovalRequest request)
        {
            try
            {
                var response = await _container.ReplaceItemAsync(
                    item: request,
                    id: request.RequestId,
                    partitionKey: new PartitionKey(request.AgentId),
                    requestOptions: new ItemRequestOptions { IfMatchEtag = request.ETag });
                request.ETag = response.ETag;
                return true;
            }
            catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.PreconditionFailed)
            {
                return false;
            }
        }

        public async Task UpdateApprovalRequestAsync(string requestId, string agentId, ApprovalRequest request)
        {
            try
            {
                // Status, ApprovedAt, ApproverEmail を更新
                await _container.UpsertItemAsync(
                    item: request,
                    partitionKey: new PartitionKey(agentId)
                );

                _logger?.LogInformation($"Updated approval request: {requestId}");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, $"Error updating approval request: {requestId}");
                throw;
            }
        }

        public async Task DeleteApprovalRequestAsync(string requestId, string agentId)
        {
            try
            {
                await _container.DeleteItemAsync<ApprovalRequest>(
                    id: requestId,
                    partitionKey: new PartitionKey(agentId)
                );

                _logger?.LogInformation($"Deleted approval request: {requestId}");
            }
            catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                _logger?.LogWarning($"Approval request not found for deletion: {requestId}");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, $"Error deleting approval request: {requestId}");
                throw;
            }
        }
    }
}

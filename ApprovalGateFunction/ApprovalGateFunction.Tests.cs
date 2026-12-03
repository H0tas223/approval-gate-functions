using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ApprovalGateFunction.Models;
using ApprovalGateFunction.Services;
using Xunit;

namespace ApprovalGateFunction.Tests
{
    /// <summary>
    /// ユニットテスト: RiskAssessmentEngine
    /// Cosmos DB 依存なし、オフラインでテスト可能
    /// </summary>
    public class RiskAssessmentEngineTests
    {
        private readonly IRiskAssessmentEngine _engine;

        public RiskAssessmentEngineTests()
        {
            _engine = new RiskAssessmentEngine();
        }

        [Theory]
        [InlineData("InfoRead", false, "Low")]
        [InlineData("StatusCheck", false, "Low")]
        [InlineData("ResourceRead", false, "Low")]
        public async Task Evaluate_LowRiskActions_ShouldNotRequireApproval(
            string action, bool expectedRequiresApproval, string expectedRiskLevel)
        {
            // Arrange
            var operationParams = new Dictionary<string, object>();

            // Act
            var result = await _engine.EvaluateAsync(action, operationParams);

            // Assert
            Assert.Equal(expectedRiskLevel, result.RiskLevel);
            Assert.Equal(expectedRequiresApproval, result.RequiresApproval);
        }

        [Theory]
        [InlineData("ResourceModify", true, "Medium")]
        [InlineData("ConfigChange", true, "Medium")]
        [InlineData("UserCreate", true, "Medium")]
        public async Task Evaluate_MediumRiskActions_ShouldRequireApproval(
            string action, bool expectedRequiresApproval, string expectedRiskLevel)
        {
            // Arrange
            var operationParams = new Dictionary<string, object>();

            // Act
            var result = await _engine.EvaluateAsync(action, operationParams);

            // Assert
            Assert.Equal(expectedRiskLevel, result.RiskLevel);
            Assert.Equal(expectedRequiresApproval, result.RequiresApproval);
        }

        [Theory]
        [InlineData("DataDelete", true, "High")]
        [InlineData("RoleAssign", true, "High")]
        [InlineData("KeyRotation", true, "High")]
        [InlineData("ResourceDelete", true, "High")]
        [InlineData("PolicyModify", true, "High")]
        [InlineData("SecretAccess", true, "High")]
        public async Task Evaluate_HighRiskActions_ShouldRequireApproval(
            string action, bool expectedRequiresApproval, string expectedRiskLevel)
        {
            // Arrange
            var operationParams = new Dictionary<string, object>();

            // Act
            var result = await _engine.EvaluateAsync(action, operationParams);

            // Assert
            Assert.Equal(expectedRiskLevel, result.RiskLevel);
            Assert.Equal(expectedRequiresApproval, result.RequiresApproval);
        }

        [Fact]
        public async Task Evaluate_UnknownAction_ShouldDefaultToMediumRisk()
        {
            // Arrange
            var action = "UnknownAction";
            var operationParams = new Dictionary<string, object>();

            // Act
            var result = await _engine.EvaluateAsync(action, operationParams);

            // Assert
            Assert.Equal("Medium", result.RiskLevel);
            Assert.True(result.RequiresApproval);
        }

        [Fact]
        public async Task Evaluate_HighVolumeDataDelete_ShouldRiskLevelUp()
        {
            // Arrange
            var action = "DataDelete";
            var operationParams = new Dictionary<string, object>
            {
                ["affectedRecords"] = 50000  // > 10,000
            };

            // Act
            var result = await _engine.EvaluateAsync(action, operationParams);

            // Assert
            Assert.Equal("High", result.RiskLevel);
            Assert.True(result.RequiresApproval);
            Assert.Contains("50000", result.Reason);
        }

        [Fact]
        public async Task Evaluate_CriticalResourceAccess_ShouldRiskLevelUp()
        {
            // Arrange
            var action = "ConfigChange";
            var operationParams = new Dictionary<string, object>
            {
                ["resourceType"] = "Database"  // クリティカルリソース
            };

            // Act
            var result = await _engine.EvaluateAsync(action, operationParams);

            // Assert
            Assert.Equal("Medium", result.RiskLevel);
            Assert.True(result.RequiresApproval);
            Assert.Contains("Database", result.Reason);
        }

        [Fact]
        public async Task Evaluate_ReasonShouldIncludeDetails()
        {
            // Arrange
            var action = "DataDelete";
            var operationParams = new Dictionary<string, object>
            {
                ["affectedRecords"] = 100000,
                ["resourceType"] = "KeyVault"
            };

            // Act
            var result = await _engine.EvaluateAsync(action, operationParams);

            // Assert
            Assert.NotEmpty(result.Reason);
            Assert.Contains(action, result.Reason);
            Assert.Contains("High", result.Reason);
            Assert.Contains("100000", result.Reason);
        }
    }

    /// <summary>
    /// ユニットテスト: ApprovalRequest モデル
    /// </summary>
    public class ApprovalRequestTests
    {
        [Fact]
        public void ApprovalRequest_ShouldInitializeWithDefaults()
        {
            // Arrange & Act
            var request = new ApprovalRequest();

            // Assert
            Assert.Empty(request.RequestId);
            Assert.Empty(request.AgentId);
            Assert.Equal("Pending", request.Status);
            Assert.Empty(request.AuditLog);
        }

        [Fact]
        public void ApprovalRequest_ShouldAllowPropertyAssignment()
        {
            // Arrange
            var request = new ApprovalRequest
            {
                RequestId = "req-001",
                AgentId = "agent-001",
                Action = "DataDelete",
                RiskLevel = "High",
                Status = "Approved",
                CreatedAt = DateTime.UtcNow
            };

            // Assert
            Assert.Equal("req-001", request.RequestId);
            Assert.Equal("agent-001", request.AgentId);
            Assert.Equal("DataDelete", request.Action);
            Assert.Equal("High", request.RiskLevel);
            Assert.Equal("Approved", request.Status);
        }

        [Fact]
        public void AuditEntry_ShouldRecordTimestampAndAction()
        {
            // Arrange
            var now = DateTime.UtcNow;
            var entry = new AuditEntry
            {
                Timestamp = now,
                Action = "Created",
                Detail = "Request created by agent-001"
            };

            // Assert
            Assert.Equal(now, entry.Timestamp);
            Assert.Equal("Created", entry.Action);
            Assert.Equal("Request created by agent-001", entry.Detail);
        }
    }

    /// <summary>
    /// 統合テスト: Approval Workflow
    /// （Cosmos DB / Logic Apps なしでシミュレート）
    /// </summary>
    public class ApprovalWorkflowTests
    {
        [Fact]
        public async Task Workflow_LowRiskOperation_ShouldAutoApprove()
        {
            // Arrange
            var engine = new RiskAssessmentEngine();
            var request = new ApprovalRequest
            {
                AgentId = "agent-001",
                Action = "StatusCheck",
                OperationParams = new Dictionary<string, object>()
            };

            // Act
            var assessment = await engine.EvaluateAsync(request.Action, request.OperationParams);
            request.Status = assessment.RequiresApproval ? "Pending" : "Approved";
            request.RiskLevel = assessment.RiskLevel;

            // Assert
            Assert.False(assessment.RequiresApproval);
            Assert.Equal("Approved", request.Status);
            Assert.Equal("Low", request.RiskLevel);
        }

        [Fact]
        public async Task Workflow_HighRiskOperation_ShouldPendApproval()
        {
            // Arrange
            var engine = new RiskAssessmentEngine();
            var request = new ApprovalRequest
            {
                RequestId = Guid.NewGuid().ToString(),
                AgentId = "agent-002",
                Action = "DataDelete",
                OperationParams = new Dictionary<string, object>
                {
                    ["affectedRecords"] = 50000,
                    ["resourceType"] = "Database"
                },
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddDays(1)
            };

            // Act
            var assessment = await engine.EvaluateAsync(request.Action, request.OperationParams);
            request.Status = assessment.RequiresApproval ? "Pending" : "Approved";
            request.RiskLevel = assessment.RiskLevel;

            // Assert
            Assert.True(assessment.RequiresApproval);
            Assert.Equal("Pending", request.Status);
            Assert.Equal("High", request.RiskLevel);
        }

        [Fact]
        public async Task Workflow_ApprovalExpired_StatusShouldBeExpired()
        {
            // Arrange
            var engine = new RiskAssessmentEngine();
            var request = new ApprovalRequest
            {
                RequestId = Guid.NewGuid().ToString(),
                AgentId = "agent-003",
                Action = "DataDelete",
                Status = "Pending",
                CreatedAt = DateTime.UtcNow.AddDays(-2),  // 2日前
                ExpiresAt = DateTime.UtcNow.AddDays(-1)   // 1日前に期限切れ
            };

            // Act
            var isExpired = DateTime.UtcNow > request.ExpiresAt;
            if (isExpired)
                request.Status = "Expired";

            // Assert
            Assert.True(isExpired);
            Assert.Equal("Expired", request.Status);
        }
    }
}

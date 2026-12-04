namespace ApprovalGateFunction.Models
{
    /// <summary>
    /// 承認要求ドキュメント
    /// Cosmos DB に保存されるエンティティ
    /// </summary>
    public class ApprovalRequest
    {
        // Cosmos DB 必須の "id" と一意キー "/requestId" の両方に同じ値を出力
        [Newtonsoft.Json.JsonProperty("id")]
        public string Id { get => RequestId; set => RequestId = value; }

        public string RequestId { get; set; } = string.Empty;
        
        public string AgentId { get; set; } = string.Empty;
        
        public string Action { get; set; } = string.Empty;
        
        public string RiskLevel { get; set; } = string.Empty;  // Low | Medium | High
        
        public Dictionary<string, object> OperationParams { get; set; } = new();
        
        public string Status { get; set; } = "Pending";  // Pending | Approved | Rejected | Expired
        
        public string ApproverGroup { get; set; } = string.Empty;
        
        public string? ApproverEmail { get; set; }
        
        public DateTime CreatedAt { get; set; }
        
        public DateTime? ApprovedAt { get; set; }
        
        public DateTime ExpiresAt { get; set; }
        
        public List<AuditEntry> AuditLog { get; set; } = new();
    }

    /// <summary>
    /// 監査ログエントリ
    /// </summary>
    public class AuditEntry
    {
        public DateTime Timestamp { get; set; }
        
        public string Action { get; set; } = string.Empty;  // Created | Approved | Rejected | Expired
        
        public string Detail { get; set; } = string.Empty;
    }

    /// <summary>
    /// リスク判定結果
    /// </summary>
    public class RiskAssessment
    {
        public string Action { get; set; } = string.Empty;
        
        public string RiskLevel { get; set; } = string.Empty;  // Low | Medium | High
        
        public bool RequiresApproval { get; set; }
        
        public string Reason { get; set; } = string.Empty;
    }
}

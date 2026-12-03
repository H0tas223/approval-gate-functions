using ApprovalGateFunction.Models;

namespace ApprovalGateFunction.Services
{
    /// <summary>
    /// リスク判定エンジン
    /// 操作のリスクレベルを判定し、承認要否を決定する
    /// </summary>
    public interface IRiskAssessmentEngine
    {
        Task<RiskAssessment> EvaluateAsync(string action, Dictionary<string, object> operationParams);
    }

    public class RiskAssessmentEngine : IRiskAssessmentEngine
    {
        // リスク判定ルール
        private static readonly Dictionary<string, (bool RequiresApproval, string RiskLevel)> RuleMap = new()
        {
            // 低リスク：承認不要
            ["InfoRead"] = (false, "Low"),
            ["StatusCheck"] = (false, "Low"),
            ["ResourceRead"] = (false, "Low"),

            // 中リスク：条件付き承認
            ["ResourceModify"] = (true, "Medium"),
            ["ConfigChange"] = (true, "Medium"),
            ["UserCreate"] = (true, "Medium"),

            // 高リスク：人間による承認必須
            ["DataDelete"] = (true, "High"),
            ["RoleAssign"] = (true, "High"),
            ["KeyRotation"] = (true, "High"),
            ["ResourceDelete"] = (true, "High"),
            ["PolicyModify"] = (true, "High"),
            ["SecretAccess"] = (true, "High"),
        };

        public async Task<RiskAssessment> EvaluateAsync(string action, Dictionary<string, object> operationParams)
        {
            // ベースルール評価
            if (!RuleMap.TryGetValue(action, out var rule))
            {
                // デフォルト：ルールにないものは中リスク
                rule = (true, "Medium");
            }

            // 追加判定：影響度
            var affectedRecords = GetIntValue(operationParams, "affectedRecords", 0);
            var resourceType = GetStringValue(operationParams, "resourceType", "");

            // 影響度判定
            if (affectedRecords > 10000)
            {
                rule.RequiresApproval = true;
                rule.RiskLevel = "High";
            }

            // クリティカルリソース判定
            if (IsCriticalResource(resourceType))
            {
                rule.RequiresApproval = true;
                if (rule.RiskLevel != "High")
                    rule.RiskLevel = "Medium";
            }

            // 非同期処理（遅延なし、スムーズな完了）
            await Task.CompletedTask;

            return new RiskAssessment
            {
                Action = action,
                RiskLevel = rule.RiskLevel,
                RequiresApproval = rule.RequiresApproval,
                Reason = GenerateReason(action, rule.RiskLevel, affectedRecords, resourceType)
            };
        }

        private static bool IsCriticalResource(string resourceType) =>
            resourceType switch
            {
                "Database" => true,
                "KeyVault" => true,
                "RoleDefinition" => true,
                "NetworkInterface" => true,
                _ => false
            };

        private static string GenerateReason(string action, string riskLevel, int affectedRecords, string resourceType)
        {
            var reasons = new List<string>();

            reasons.Add($"Action: {action}");
            reasons.Add($"Risk Level: {riskLevel}");

            if (affectedRecords > 10000)
                reasons.Add($"High impact: {affectedRecords:N0} records affected");

            if (IsCriticalResource(resourceType))
                reasons.Add($"Critical resource: {resourceType}");

            return string.Join(" | ", reasons);
        }

        private static int GetIntValue(Dictionary<string, object> dict, string key, int defaultValue)
        {
            if (dict.TryGetValue(key, out var value))
            {
                if (int.TryParse(value?.ToString(), out var result))
                    return result;
            }
            return defaultValue;
        }

        private static string GetStringValue(Dictionary<string, object> dict, string key, string defaultValue)
        {
            if (dict.TryGetValue(key, out var value))
                return value?.ToString() ?? defaultValue;
            return defaultValue;
        }
    }
}

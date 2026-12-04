using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Newtonsoft.Json.Linq;

namespace ApprovalGateFunction.Services
{
    /// <summary>
    /// 操作パラメータの正規化とハッシュ計算
    /// </summary>
    public static class OperationParams
    {
        /// <summary>
        /// System.Text.Json の JsonElement を .NET の基本型に変換する。
        /// Cosmos SDK（Newtonsoft.Json）は JsonElement を正しくシリアライズできないため、保存前に必ず変換する。
        /// </summary>
        public static Dictionary<string, object> Normalize(Dictionary<string, object>? source)
        {
            var result = new Dictionary<string, object>();
            if (source == null) return result;
            foreach (var (key, value) in source)
            {
                result[key] = ToPlain(value)!;
            }
            return result;
        }

        private static object? ToPlain(object? value) => value switch
        {
            JsonElement e => FromElement(e),
            _ => value
        };

        private static object? FromElement(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Number => e.TryGetInt64(out var l) ? l : e.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.Array => e.EnumerateArray().Select(FromElement).ToList(),
            JsonValueKind.Object => e.EnumerateObject().ToDictionary(p => p.Name, p => FromElement(p.Value)),
            _ => e.GetRawText()
        };

        /// <summary>
        /// action と operationParams の SHA-256 ハッシュ（キーをソートした正規化 JSON）。
        /// 受付時と実行時で同じ値になることを確認し、承認後の内容差し替えを検出する。
        /// </summary>
        public static string ComputeHash(string action, Dictionary<string, object> operationParams)
        {
            var canonical = new JObject
            {
                ["action"] = action,
                ["operationParams"] = Canonicalize(JToken.FromObject(operationParams))
            }.ToString(Newtonsoft.Json.Formatting.None);

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        }

        private static JToken Canonicalize(JToken token) => token switch
        {
            JObject o => new JObject(o.Properties()
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => new JProperty(p.Name, Canonicalize(p.Value)))),
            JArray a => new JArray(a.Select(Canonicalize)),
            _ => token
        };

        public static string? GetString(Dictionary<string, object> operationParams, string key) =>
            operationParams.TryGetValue(key, out var v) ? v?.ToString() : null;
    }
}

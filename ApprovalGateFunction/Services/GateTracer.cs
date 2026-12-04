using System.Diagnostics;
using ApprovalGateFunction.Models;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;

namespace ApprovalGateFunction.Services
{
    /// <summary>
    /// 承認依頼のトレースを、キューや Logic Apps を経由した後続処理（承認結果の記録・代理実行）へ引き継ぐ。
    /// 依頼時に保存した W3C traceparent を親にした要求テレメトリを開始し、その中のログと依存関係（Cosmos DB など）を
    /// 依頼と同じ operation_Id で記録する。これで requestId → traceId から一連の処理をたどれる。
    /// </summary>
    public interface IGateTracer
    {
        /// <summary>
        /// 依頼のトレースにつながる処理を開始する。traceparent が保存されていない・不正な場合は null（通常のトレースのまま）。
        /// </summary>
        GateOperation? StartLinkedOperation(string name, ApprovalRequest request);
    }

    public sealed class GateTracer : IGateTracer
    {
        private readonly TelemetryClient _telemetryClient;

        public GateTracer(TelemetryClient telemetryClient)
        {
            _telemetryClient = telemetryClient;
        }

        public GateOperation? StartLinkedOperation(string name, ApprovalRequest request)
        {
            if (!TryParseTraceParent(request.TraceParent, out var parent))
            {
                return null;
            }

            // 起動元（キュー トリガー・Logic Apps からの HTTP）のトレースからも、引き継ぎ先をたどれるようにする
            var sourceTraceId = Activity.Current?.TraceId.ToHexString();

            var activity = new Activity(name);
            activity.SetParentId(parent.TraceId, parent.SpanId, parent.TraceFlags);

            var holder = _telemetryClient.StartOperation<RequestTelemetry>(activity);
            var telemetry = holder.Telemetry;
            telemetry.Name = name;
            telemetry.Source = "approval-gate";
            telemetry.Properties["requestId"] = request.RequestId;
            telemetry.Properties["agentId"] = request.AgentId;
            telemetry.Properties["action"] = request.Action;
            telemetry.Properties["riskLevel"] = request.RiskLevel;
            if (!string.IsNullOrEmpty(request.CorrelationId))
            {
                telemetry.Properties["correlationId"] = request.CorrelationId;
            }
            if (!string.IsNullOrEmpty(sourceTraceId))
            {
                telemetry.Properties["sourceOperationId"] = sourceTraceId;
            }

            return new GateOperation(holder);
        }

        internal static bool TryParseTraceParent(string? traceParent, out ActivityContext context)
        {
            context = default;
            return !string.IsNullOrWhiteSpace(traceParent)
                && ActivityContext.TryParse(traceParent, null, out context)
                && context.TraceId != default
                && context.SpanId != default;
        }
    }

    /// <summary>
    /// 引き継いだ処理。Dispose で要求テレメトリを送る。結果は Complete で設定する（未設定なら失敗として記録）。
    /// </summary>
    public sealed class GateOperation : IDisposable
    {
        private readonly IOperationHolder<RequestTelemetry> _holder;
        private bool _completed;

        internal GateOperation(IOperationHolder<RequestTelemetry> holder)
        {
            _holder = holder;
        }

        public string TraceId => _holder.Telemetry.Context.Operation.Id;

        public void Complete(string status, bool success)
        {
            _holder.Telemetry.Properties["status"] = status;
            _holder.Telemetry.ResponseCode = status;
            _holder.Telemetry.Success = success;
            _completed = true;
        }

        public void Dispose()
        {
            if (!_completed)
            {
                _holder.Telemetry.ResponseCode = "Error";
                _holder.Telemetry.Success = false;
            }
            // Dispose で StopOperation され、要求テレメトリが送られる
            _holder.Dispose();
        }
    }
}

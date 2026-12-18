using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ApprovalGateFunction.Services;
using ApprovalGateFunction.Executors;
using Polly;
using Polly.Extensions.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Cosmos;
using Azure.Identity;

var host = new HostBuilder()
    .ConfigureFunctionsWorkerDefaults()
    .ConfigureServices(services =>
    {
        // Application Insights
        services.AddApplicationInsightsTelemetryWorkerService();
        services.ConfigureFunctionsApplicationInsights();

        // Cosmos DB
        // Azure: COSMOSDB_ENDPOINT + Managed Identity / Local: COSMOSDB_CONNECTION_STRING
        services.AddSingleton(provider =>
        {
            var connectionString = Environment.GetEnvironmentVariable("COSMOSDB_CONNECTION_STRING");
            var options = new CosmosClientOptions
            {
                SerializerOptions = new CosmosSerializationOptions { PropertyNamingPolicy = CosmosPropertyNamingPolicy.CamelCase },
                // プライベート エンドポイント経由では Direct モードが 443 以外のポートを使い、NSG（443 のみ許可）で止まるため Gateway モードにする
                ConnectionMode = ConnectionMode.Gateway
            };
            return !string.IsNullOrEmpty(connectionString)
                ? new CosmosClient(connectionString, options)
                : new CosmosClient(
                    Environment.GetEnvironmentVariable("COSMOSDB_ENDPOINT")
                        ?? throw new InvalidOperationException("COSMOSDB_ENDPOINT or COSMOSDB_CONNECTION_STRING must be set."),
                    new DefaultAzureCredential(),
                    options);
        });
        services.AddSingleton<ICosmosDbStateManager>(provider =>
            new CosmosDbStateManager(provider.GetRequiredService<CosmosClient>(), databaseId: "ApprovalGateDB", containerId: "ApprovalRequests"));

        // 実行制御: 実行キューと操作ごとの実行処理（登録された action だけを受け付ける）
        services.AddSingleton<IExecutionQueue>(_ => ExecutionQueue.FromEnvironment());
        services.AddSingleton(provider =>
            new TargetDataContainers(
                provider.GetRequiredService<CosmosClient>(),
                databaseId: "ApprovalGateDB",
                allowedContainers: Environment.GetEnvironmentVariable("EXECUTOR_ALLOWED_CONTAINERS")));
        services.AddSingleton<IActionExecutor, InfoReadExecutor>();
        services.AddSingleton<IActionExecutor, DataDeleteExecutor>();

        // 承認依頼のトレースを後続処理（承認結果の記録・代理実行）へ引き継ぐ
        services.AddSingleton<IGateTracer, GateTracer>();

        // Risk Assessment Engine
        services.AddSingleton<IRiskAssessmentEngine, RiskAssessmentEngine>();

        // Logic Apps Client
        services.AddScoped<ILogicAppsClient>(provider =>
            new LogicAppsClient(
                logicAppsUrl: Environment.GetEnvironmentVariable("LOGIC_APPS_CALLBACK_URL") 
                    ?? "https://prod-xx.japaneast.logic.azure.com/triggers/manual/run",
                httpClientFactory: provider.GetRequiredService<IHttpClientFactory>()
            )
        );

        // HTTP Client Factory
        services.AddHttpClient()
            .ConfigureHttpClientDefaults(builder =>
            {
                builder.AddPolicyHandler(GetRetryPolicy());
            });
    })
    .ConfigureLogging(logging =>
    {
        // Application Insights の既定のフィルター（Warning 以上）を外し、ゲートの判断・実行の Information ログもトレースに残す
        logging.Services.Configure<LoggerFilterOptions>(options =>
        {
            var defaultRule = options.Rules.FirstOrDefault(rule =>
                rule.ProviderName == "Microsoft.Extensions.Logging.ApplicationInsights.ApplicationInsightsLoggerProvider");
            if (defaultRule != null)
            {
                options.Rules.Remove(defaultRule);
            }
        });
        logging.AddFilter("System.Net.Http", LogLevel.Warning);
        logging.AddFilter("Microsoft", LogLevel.Warning);
    })
    .Build();

static IAsyncPolicy<HttpResponseMessage> GetRetryPolicy()
{
    return HttpPolicyExtensions
        .HandleTransientHttpError()
        .OrResult(r => r.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        .WaitAndRetryAsync(
            retryCount: 3,
            sleepDurationProvider: retryAttempt =>
                TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)),
            onRetry: (outcome, timespan, retryCount, context) =>
            {
                // ログ出力（Application Insights）
            }
        );
}

host.RunAsync().Wait();

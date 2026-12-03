using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ApprovalGateFunction.Services;
using ApprovalGateFunction.Configurations;
using Microsoft.ApplicationInsights.WorkerService;

var host = new HostBuilder()
    .ConfigureFunctionsWorkerDefaults()
    .ConfigureServices(services =>
    {
        // Application Insights
        services.AddApplicationInsightsTelemetryWorkerService();
        services.ConfigureFunctionsApplicationInsights();

        // Cosmos DB
        services.AddSingleton<ICosmosDbStateManager>(provider =>
            new CosmosDbStateManager(
                connectionString: Environment.GetEnvironmentVariable("COSMOSDB_CONNECTION_STRING") 
                    ?? "AccountEndpoint=https://cosmos-approval-dev.documents.azure.com:443/;AccountKey=...;",
                databaseId: "ApprovalGateDB",
                containerId: "ApprovalRequests"
            )
        );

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

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ApprovalGateFunction.Services;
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
        services.AddSingleton<ICosmosDbStateManager>(provider =>
        {
            var connectionString = Environment.GetEnvironmentVariable("COSMOSDB_CONNECTION_STRING");
            var options = new CosmosClientOptions
            {
                SerializerOptions = new CosmosSerializationOptions { PropertyNamingPolicy = CosmosPropertyNamingPolicy.CamelCase }
            };
            var client = !string.IsNullOrEmpty(connectionString)
                ? new CosmosClient(connectionString, options)
                : new CosmosClient(
                    Environment.GetEnvironmentVariable("COSMOSDB_ENDPOINT")
                        ?? throw new InvalidOperationException("COSMOSDB_ENDPOINT or COSMOSDB_CONNECTION_STRING must be set."),
                    new DefaultAzureCredential(),
                    options);
            return new CosmosDbStateManager(client, databaseId: "ApprovalGateDB", containerId: "ApprovalRequests");
        });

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

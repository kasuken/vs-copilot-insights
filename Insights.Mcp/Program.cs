using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Insights.Mcp;
using vs_copilot_insights.Services;

var builder = Host.CreateApplicationBuilder(args);
// stdout is reserved exclusively for the MCP transport.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddSingleton(new InsightsTools(new ReadOnlyInsightsService(
    new GitHubCopilotService(), new ReadOnlyInsightsStore(), TimeProvider.System)));
builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<InsightsTools>();
await builder.Build().RunAsync();

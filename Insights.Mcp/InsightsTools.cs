using System.ComponentModel;
using System.Net;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using vs_copilot_insights.Services;

namespace Insights.Mcp;

[McpServerToolType]
public sealed class InsightsTools
{
    private readonly ReadOnlyInsightsService _service;

    internal InsightsTools(ReadOnlyInsightsService service) => _service = service;

    [McpServerTool(Name = "get_copilot_insights", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Read sanitized Copilot plan, quota, reset and estimated pacing for the host selected in the Insights tool window. Uses gh authentication and an undocumented GitHub endpoint; may be unavailable. Cached for up to 30 seconds. No writes or polling.")]
    public async Task<InsightsReport> GetInsightsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _service.GetInsightsAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // No upstream exception text, URLs, paths, response bodies or credentials leave this boundary.
            throw new McpException(ex switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => "GitHub returned 401. Run gh auth login for the host configured in the tool window.",
                HttpRequestException { StatusCode: HttpStatusCode.Forbidden } => "GitHub returned 403. Check Copilot access and organization policy.",
                HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "GitHub returned 404. The undocumented quota endpoint may be unavailable.",
                HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "GitHub returned 429. Wait before retrying.",
                TimeoutException or OperationCanceledException => "Quota request timed out. Retry later.",
                _ => "Quota data unavailable. Check gh installation/authentication, saved Insights host settings and connectivity. The undocumented endpoint may have changed.",
            });
        }
    }

    [McpServerTool(Name = "get_copilot_usage_trend", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Read bounded local extension usage history: sample count, staleness, heuristic confidence and estimated daily burn rate. No network request or writes. Chat alone does not collect history; use the Insights tool window to refresh it.")]
    public UsageTrendReport GetUsageTrend()
    {
        try
        {
            return _service.GetTrend();
        }
        catch (Exception)
        {
            throw new McpException("Local history unavailable. Open the Insights tool window and save valid settings, then refresh it. No files were modified.");
        }
    }
}

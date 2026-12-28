using vs_copilot_insights.Models;

namespace vs_copilot_insights.Services;

internal interface ICopilotAccountProvider
{
    Task<CopilotUserData> GetCopilotUserDataAsync(string? enterpriseUri, CancellationToken cancellationToken);
}

internal interface IGitHubTokenSource
{
    Task<string?> GetTokenAsync(string hostname, CancellationToken cancellationToken);
}

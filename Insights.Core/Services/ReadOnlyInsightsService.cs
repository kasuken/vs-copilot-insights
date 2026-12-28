namespace vs_copilot_insights.Services;

/// <summary>On-demand reads only; no polling, notifications or persistence.</summary>
internal sealed class ReadOnlyInsightsService(
    ICopilotAccountProvider provider, ReadOnlyInsightsStore store, TimeProvider clock)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private InsightsReport? _cached;
    private string? _cacheHost;
    private double _cacheLimit;

    public async Task<InsightsReport> GetInsightsAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var settings = store.LoadSettings();
            var host = GitHubHostConfiguration.Parse(settings.GitHubEnterpriseUri);
            DateTimeOffset now = clock.GetUtcNow();
            if (_cached is not null && _cacheHost == host.Hostname && _cacheLimit == settings.CustomCreditLimit
                && now >= _cached.RetrievedAtUtc && now - _cached.RetrievedAtUtc < TimeSpan.FromSeconds(30))
            {
                return _cached;
            }
            var data = await provider.GetCopilotUserDataAsync(host.EnterpriseUri, cancellationToken);
            now = clock.GetUtcNow();
            _cached = InsightsReports.Account(data, settings.CustomCreditLimit, now, now);
            _cacheHost = host.Hostname;
            _cacheLimit = settings.CustomCreditLimit;
            return _cached;
        }
        finally
        {
            _gate.Release();
        }
    }

    public UsageTrendReport GetTrend()
    {
        var settings = store.LoadSettings();
        var host = GitHubHostConfiguration.Parse(settings.GitHubEnterpriseUri);
        return InsightsReports.Trend(store.LoadHistory(host.Hostname), clock);
    }
}

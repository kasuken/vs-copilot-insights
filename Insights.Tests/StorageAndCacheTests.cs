using vs_copilot_insights.Models;
using vs_copilot_insights.Services;
using Xunit;

namespace Insights.Tests;

public sealed class StorageAndCacheTests
{
    [Fact]
    public void MissingStoreDoesNotCreateAnything()
    {
        using var directory = new TestDirectory();
        string absent = Path.Combine(directory.Path, "absent");
        var store = new ReadOnlyInsightsStore(absent, new TestClock());
        Assert.Equal(0, store.LoadSettings().CustomCreditLimit);
        Assert.Equal("missing", store.LoadHistory("github.com").Status);
        Assert.False(Directory.Exists(absent));
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("null")]
    [InlineData("{\"githubEnterpriseUri\":\"http://unsafe.test\"}")]
    [InlineData("{\"customCreditLimit\":-1}")]
    public void InvalidSettingsFailClosed(string json)
    {
        using var directory = new TestDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "settings.json"), json);
        Assert.Throws<InvalidOperationException>(() => new ReadOnlyInsightsStore(directory.Path, new TestClock()).LoadSettings());
    }

    [Fact]
    public void HostPathsMatchLegacyHashAndDoNotMixHistory()
    {
        using var directory = new TestDirectory();
        var clock = new TestClock();
        directory.Write("snapshots.json", new[] { new LocalSnapshot { Timestamp = clock.Now.ToString("o"), PremiumEntitlement = 100, PremiumRemaining = 60 } });
        var store = new ReadOnlyInsightsStore(directory.Path, clock);
        Assert.Single(store.LoadHistory("github.com").Snapshots);
        Assert.Empty(store.LoadHistory("tenant.ghe.com").Snapshots);
        Assert.NotEqual(LocalStoragePaths.ForHost(directory.Path, "snapshots.json", "a.ghe.com"), LocalStoragePaths.ForHost(directory.Path, "snapshots.json", "b.ghe.com"));
        Assert.Contains("hosts", LocalStoragePaths.ForHost(directory.Path, "snapshots.json", "tenant.ghe.com"));
    }

    [Fact]
    public void ReaderBoundsHistoryAndNeverWrites()
    {
        using var directory = new TestDirectory();
        var clock = new TestClock();
        directory.Write("snapshots.json", Enumerable.Range(0, 100).Select(i => new LocalSnapshot
        {
            Timestamp = clock.Now.AddHours(-i).ToString("o"), PremiumEntitlement = 1000, PremiumRemaining = 500 + i,
        }));
        string path = Path.Combine(directory.Path, "snapshots.json");
        string before = File.ReadAllText(path);
        var result = new ReadOnlyInsightsStore(directory.Path, clock).LoadHistory("github.com");
        Assert.Equal(90, result.Snapshots.Count);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(directory.Path));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{invalid}")]
    public void CorruptHistoryIsUnavailable(string json)
    {
        using var directory = new TestDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "snapshots.json"), json);
        Assert.Equal("unavailable", new ReadOnlyInsightsStore(directory.Path, new TestClock()).LoadHistory("github.com").Status);
    }

    [Fact]
    public void OversizeHistoryIsUnavailable()
    {
        using var directory = new TestDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "snapshots.json"), new string(' ', 262_145));
        Assert.Equal("unavailable", new ReadOnlyInsightsStore(directory.Path, new TestClock()).LoadHistory("github.com").Status);
    }

    [Fact]
    public void HistoryStopsAtInferredResetAndDropsFutureAndInvalidSamples()
    {
        using var directory = new TestDirectory();
        var clock = new TestClock();
        directory.Write("snapshots.json", new LocalSnapshot?[]
        {
            null,
            new() { Timestamp = clock.Now.AddDays(1).ToString("o"), PremiumEntitlement = 100, PremiumRemaining = 10 },
            new() { Timestamp = clock.Now.ToString("o"), PremiumEntitlement = 100, PremiumRemaining = 90 },
            new() { Timestamp = clock.Now.AddDays(-1).ToString("o"), PremiumEntitlement = 100, PremiumRemaining = 10 },
            new() { Timestamp = "bad", PremiumEntitlement = 100, PremiumRemaining = 20 },
        });
        Assert.Single(new ReadOnlyInsightsStore(directory.Path, clock).LoadHistory("github.com").Snapshots);
    }

    [Fact]
    public async Task RepeatedConcurrentReadsCoalesceAndExpireWithoutWrites()
    {
        using var directory = new TestDirectory();
        var provider = new FakeAccountProvider();
        var clock = new TestClock();
        var service = new ReadOnlyInsightsService(provider, new(directory.Path, clock), clock);
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => service.GetInsightsAsync(default)));
        Assert.Equal(1, provider.Calls);
        clock.Now = clock.Now.AddSeconds(31);
        await service.GetInsightsAsync(default);
        Assert.Equal(2, provider.Calls);
        Assert.Empty(Directory.GetFiles(directory.Path));
    }

    [Fact]
    public async Task HostAndBudgetChangesInvalidateCache()
    {
        using var directory = new TestDirectory();
        var provider = new FakeAccountProvider();
        var clock = new TestClock();
        var service = new ReadOnlyInsightsService(provider, new(directory.Path, clock), clock);
        await service.GetInsightsAsync(default);
        directory.Write("settings.json", new InsightsSettings { GitHubEnterpriseUri = "https://tenant.ghe.com" });
        await service.GetInsightsAsync(default);
        directory.Write("settings.json", new InsightsSettings { GitHubEnterpriseUri = "https://tenant.ghe.com", CustomCreditLimit = 200 });
        await service.GetInsightsAsync(default);
        Assert.Equal(3, provider.Calls);
    }

    [Theory]
    [InlineData("http://github.com")]
    [InlineData("https://user:pass@github.com")]
    [InlineData("https://tenant.ghe.com/path")]
    [InlineData("https://tenant.ghe.com?secret=1")]
    public void HostValidationRejectsUnsafeInput(string input) => Assert.Throws<ArgumentException>(() => GitHubHostConfiguration.Parse(input));
}

using System.Text.Json;
using vs_copilot_insights.Models;
using vs_copilot_insights.Services;
using Xunit;

namespace Insights.Tests;

public sealed class QuotaAndAnalyticsTests
{
    private static QuotaSnapshot Quota(double remaining = 40, bool unlimited = false) => new()
    {
        QuotaId = "premium_interactions", Entitlement = 100, Remaining = remaining,
        QuotaRemaining = remaining, Unlimited = unlimited, OveragePermitted = true,
    };

    [Theory]
    [InlineData(0, 100, 40)]
    [InlineData(50, 100, 40)]
    [InlineData(200, 200, 140)]
    [InlineData(-1, 100, 40)]
    [InlineData(10000001, 100, 40)]
    public void EffectiveBudgetPreservesUsage(double custom, double expectedLimit, double expectedRemaining)
    {
        var quota = QuotaCalculations.GetEffectiveQuota(Quota(), custom);
        Assert.Equal(expectedLimit, quota.Entitlement);
        Assert.Equal(expectedRemaining, quota.Remaining);
    }

    [Fact]
    public void CustomBudgetDoesNotHidePlanOverage()
    {
        var now = new TestClock().Now;
        var data = new CopilotUserData { QuotaSnapshots = new() { ["premium"] = Quota(-20) } };
        var report = InsightsReports.Account(data, 200, now, now);
        var quota = Assert.Single(report.Quotas);
        Assert.Equal(80, quota.Remaining);
        Assert.Equal(20, quota.PlanOverage);
        Assert.Equal(0.20, quota.EstimatedOverageCostUsd);
        Assert.True(quota.CustomLimitApplied);
    }

    [Fact]
    public void UnlimitedHasNoNumericBudgetOrPacing()
    {
        var now = new TestClock().Now;
        var data = new CopilotUserData { QuotaSnapshots = new() { ["p"] = Quota(unlimited: true) }, QuotaResetDateUtc = now.AddDays(10).ToString("o") };
        var quota = Assert.Single(InsightsReports.Account(data, 200, now, now).Quotas);
        Assert.True(quota.Unlimited);
        Assert.Null(quota.Remaining);
        Assert.Null(quota.Pacing);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void ResetBoundaryOnlyProvidesPacingInFuture(int delta)
    {
        var now = new TestClock().Now;
        var data = new CopilotUserData { QuotaSnapshots = new() { ["p"] = Quota() }, QuotaResetDateUtc = now.AddSeconds(delta).ToString("o") };
        Assert.Equal(delta > 0, InsightsReports.Account(data, 0, now, now).Quotas[0].Pacing is not null);
    }

    [Fact]
    public void PacingMatchesExistingWorkweekAssumptions()
    {
        var budget = QuotaCalculations.ComputePacingBudget(700, 7);
        Assert.Equal(100, budget.Daily);
        Assert.Equal(700, budget.Weekly);
        Assert.Equal(140, budget.PerWorkday);
        Assert.Equal(17, budget.PerHour);
        Assert.Equal(default, QuotaCalculations.ComputePacingBudget(700, 0));
    }

    [Fact]
    public void SanitizedReportExcludesUntrustedStringsAndIdentity()
    {
        const string secret = "ghp_SECRET_tracking_org_login";
        var now = new TestClock().Now;
        var data = new CopilotUserData
        {
            Login = secret, RawJson = secret, TrackingId = secret, CopilotPlan = secret,
            AccessTypeSku = secret, AssignedDate = secret, QuotaResetDateUtc = secret,
            OrganizationList = [new() { Name = secret, Login = secret }],
            QuotaSnapshots = new() { ["unknown"] = new() { QuotaId = secret }, ["p"] = Quota() },
        };
        string json = JsonSerializer.Serialize(InsightsReports.Account(data, 0, now, now));
        Assert.DoesNotContain(secret, json);
        Assert.DoesNotContain("Tracking", json);
        Assert.DoesNotContain("RawJson", json);
        Assert.Contains("Unknown", json);
    }

    [Theory]
    [InlineData(0, "insufficient")]
    [InlineData(1, "low")]
    [InlineData(3, "medium")]
    [InlineData(7, "high")]
    public void ConfidenceRequiresUsableIntervals(int intervals, string confidence)
    {
        var clock = new TestClock();
        var history = Enumerable.Range(0, intervals + 1).Select(i => new LocalSnapshot
        {
            Timestamp = clock.Now.AddHours(-24 * i).ToString("o"), PremiumEntitlement = 1000, PremiumRemaining = 500 + i * 10,
        }).ToList();
        var report = InsightsReports.Trend(new(history, "available"), clock);
        Assert.Equal(confidence, report.Confidence);
        Assert.Equal(intervals == 0, report.InsufficientHistory);
        Assert.Equal(intervals, report.UsableIntervals);
    }

    [Fact]
    public void StaleHistoryLowersConfidenceAndMissingHistoryIsExplicit()
    {
        var clock = new TestClock();
        var history = Enumerable.Range(1, 9).Select(i => new LocalSnapshot
        {
            Timestamp = clock.Now.AddDays(-i - 1).ToString("o"), PremiumEntitlement = 1000, PremiumRemaining = 500 + i * 10,
        }).ToList();
        var report = InsightsReports.Trend(new(history, "available"), clock);
        Assert.True(report.Stale);
        Assert.Equal("low", report.Confidence);
        var missing = InsightsReports.Trend(new([], "missing"), clock);
        Assert.True(missing.InsufficientHistory);
        Assert.True(missing.Stale);
        Assert.Equal(0, missing.SampleCount);
    }

    [Fact]
    public void SnapshotRecordingIsBoundedAndDeterministic()
    {
        var clock = new TestClock();
        var history = new List<LocalSnapshot>();
        for (int i = 0; i < 100; i++) { UsageAnalytics.AddSnapshot(history, 1000 - i, 1000, clock); }
        Assert.Equal(90, history.Count);
        Assert.Equal(clock.Now, DateTimeOffset.Parse(history[0].Timestamp));
        Assert.False(UsageAnalytics.AddSnapshot(history, 901, 1000, clock));
        Assert.False(UsageAnalytics.AddSnapshot(history, double.NaN, 1000, clock));
    }

    [Fact]
    public void ExporterUsesSharedCustomBudget()
    {
        var markdown = MarkdownExporter.BuildMarkdown(new() { QuotaSnapshots = new() { ["p"] = Quota() } }, 200);
        Assert.Contains("**Remaining:** 140", markdown);
        Assert.Contains("**Total:** 200", markdown);
    }
}

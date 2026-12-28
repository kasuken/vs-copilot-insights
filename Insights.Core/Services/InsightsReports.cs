using System.Globalization;
using vs_copilot_insights.Models;

namespace vs_copilot_insights.Services;

// Explicit allowlists: never serialize CopilotUserData, settings, identities or raw payloads to MCP.
public sealed record QuotaReport(
    string Kind, bool Unlimited, double? PlanEntitlement, double? EffectiveLimit,
    bool CustomLimitApplied, double? Remaining, double? Used, double? PercentRemaining,
    bool OveragePermitted, double? PlanOverage, double? EstimatedOverageCostUsd,
    DateTimeOffset? SourceTimestampUtc, PacingReport? Pacing);

public sealed record PacingReport(long PerDay, long PerWeek, long PerWorkday, long PerWorkhour);

public sealed record InsightsReport(
    string Source, DateTimeOffset RetrievedAtUtc, string Plan, bool ChatEnabled,
    DateTimeOffset? ResetAtUtc, IReadOnlyList<QuotaReport> Quotas, string Limitations);

public sealed record UsageTrendReport(
    string Source, DateTimeOffset ObservedAtUtc, DateTimeOffset? LatestSnapshotUtc,
    string HistoryStatus, int SampleCount, bool Stale, bool InsufficientHistory,
    int UsableIntervals, string Confidence, string ConfidenceReason,
    double? ChangeSinceLastSnapshot, double? ChangeSinceYesterday,
    int? EstimatedDailyUsage, int? RecentDailyBurnRate, string? Trend, string Limitations);

internal static class InsightsReports
{
    public const string EndpointLimitation = "Source is the undocumented GitHub copilot_internal/user endpoint; it may change or be unavailable. A custom limit is a local budget, not an entitlement or spending authorization. Cost estimates assume USD 0.01 per credit, not a billing quote. Pacing assumes 5 workdays/week and 8 hours/workday.";

    public static InsightsReport Account(CopilotUserData data, double customLimit, DateTimeOffset retrieved, DateTimeOffset now)
    {
        DateTimeOffset? reset = ParseDate(data.QuotaResetDateUtc);
        var quotas = new List<QuotaReport>();
        foreach (string kind in new[] { "premium_interactions", "completions", "chat" })
        {
            QuotaSnapshot? raw = data.QuotaSnapshots?.Values.FirstOrDefault(q => q is not null && q.QuotaId == kind);
            if (raw is null) { continue; }
            if (!Valid(raw)) { continue; }
            QuotaSnapshot effective = kind == "premium_interactions"
                ? QuotaCalculations.GetEffectiveQuota(raw, customLimit) : raw;
            double used = Math.Max(0, effective.Entitlement - effective.QuotaRemaining);
            double planOverage = Math.Max(0, raw.Entitlement - raw.QuotaRemaining - raw.Entitlement);
            PacingReport? pacing = null;
            if (!effective.Unlimited && reset is { } date && date > now)
            {
                PacingBudget budget = QuotaCalculations.ComputePacingBudget(Math.Max(0, effective.QuotaRemaining), (date - now).TotalDays);
                pacing = new(budget.Daily, budget.Weekly, budget.PerWorkday, budget.PerHour);
            }
            quotas.Add(new(kind, raw.Unlimited,
                raw.Unlimited ? null : raw.Entitlement, raw.Unlimited ? null : effective.Entitlement,
                !raw.Unlimited && effective.Entitlement != raw.Entitlement,
                raw.Unlimited ? null : effective.QuotaRemaining, raw.Unlimited ? null : used,
                raw.Unlimited ? null : effective.Entitlement > 0 ? Math.Round(effective.QuotaRemaining / effective.Entitlement * 100, 1) : 0,
                raw.OveragePermitted, raw.Unlimited ? null : planOverage,
                raw.Unlimited || !raw.OveragePermitted ? null : planOverage * QuotaCalculations.AssumedCreditCostUsd,
                ParseDate(raw.TimestampUtc), pacing));
        }
        // Unknown plan strings are untrusted upstream content, not instructions or arbitrary output.
        string plan = data.CopilotPlan?.ToLowerInvariant() switch
        {
            "free" => "Free", "individual" => "Individual", "pro" => "Pro", "pro_plus" => "Pro Plus",
            "business" => "Business", "enterprise" => "Enterprise", _ => "Unknown",
        };
        return new("github-undocumented-api", retrieved, plan, data.ChatEnabled, reset, quotas, EndpointLimitation);
    }

    public static UsageTrendReport Trend(HistoryRead history, TimeProvider clock)
    {
        DateTimeOffset now = clock.GetUtcNow();
        DateTimeOffset? latest = history.Snapshots.Count > 0 ? ParseDate(history.Snapshots[0].Timestamp) : null;
        bool stale = latest is null || now - latest > TimeSpan.FromHours(24);
        SnapshotComparison comparisons = UsageAnalytics.GetComparisons(history.Snapshots);
        WeightedPrediction? prediction = UsageAnalytics.GetWeightedPrediction(history.Snapshots, null, null, clock);
        TrendPrediction? trend = UsageAnalytics.GetTrendPrediction(history.Snapshots);
        return new("extension-local-history", now, latest, history.Status, history.Snapshots.Count, stale,
            prediction is null, prediction?.DataPoints ?? 0, stale ? "low" : prediction?.Confidence ?? "insufficient",
            stale ? "History missing or older than 24 hours; refresh the extension tool window." : prediction?.ConfidenceReason ?? "No usable 1–72 hour consumption intervals.",
            comparisons.SinceLastRefresh, comparisons.SinceYesterday, prediction?.PredictedDailyUsage, trend?.RecentBurnRate, trend?.Trend,
            "Estimates from at most 90 local snapshots, not billing records. Only the extension writes history; chat alone does not advance it. Flat, refill and >72 hour intervals do not establish burn rate. Reset boundaries are inferred from remaining/entitlement changes, so confidence is heuristic.");
    }

    private static bool Valid(QuotaSnapshot quota) => double.IsFinite(quota.Entitlement) && quota.Entitlement >= 0
        && quota.Entitlement <= 10_000_000 && double.IsFinite(quota.QuotaRemaining)
        && Math.Abs(quota.QuotaRemaining) <= 10_000_000 && double.IsFinite(quota.Remaining)
        && Math.Abs(quota.Remaining) <= 10_000_000;

    private static DateTimeOffset? ParseDate(string? value) => DateTimeOffset.TryParse(value,
        CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date) ? date.ToUniversalTime() : null;
}

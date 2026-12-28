using vs_copilot_insights.Models;

namespace vs_copilot_insights.Services;

internal readonly record struct PacingBudget(
    long Daily, long Weekly, long PerWorkday, long PerHour,
    long BudgetEfficient, long BudgetStandard, long BudgetAdvanced);

internal static class QuotaCalculations
{
    // Estimates only: not a price quote or a guarantee of model capacity.
    public const double AssumedCreditCostUsd = 0.01;

    public static PacingBudget ComputePacingBudget(double remaining, double totalDays)
    {
        if (!double.IsFinite(remaining) || !double.IsFinite(totalDays) || totalDays <= 0 || remaining < 0)
        {
            return default;
        }

        long daily = Floor(remaining / totalDays);
        long weekly = Floor(remaining / Math.Max(1, totalDays / 7.0));
        long workingDays = Floor(totalDays * 5.0 / 7.0);
        long perWorkday = workingDays > 0 ? Floor(remaining / workingDays) : 0;
        double totalWorkingHours = workingDays * 8.0;
        long perHour = totalWorkingHours > 0 ? Floor(remaining / totalWorkingHours) : 0;
        return new(daily, weekly, perWorkday, perHour,
            Floor(remaining / 0.33 / totalDays), daily, Floor(remaining / 3.0 / totalDays));
    }

    public static QuotaSnapshot GetEffectiveQuota(QuotaSnapshot quota, double customLimit)
    {
        double used = Math.Max(0, quota.Entitlement - quota.QuotaRemaining);
        if (double.IsFinite(customLimit) && customLimit > quota.Entitlement && customLimit <= 10_000_000)
        {
            double remaining = customLimit - used;
            return new QuotaSnapshot
            {
                QuotaId = quota.QuotaId,
                TimestampUtc = quota.TimestampUtc,
                Entitlement = customLimit,
                QuotaRemaining = remaining,
                Remaining = remaining,
                PercentRemaining = remaining / customLimit * 100,
                Unlimited = quota.Unlimited,
                OveragePermitted = quota.OveragePermitted,
                OverageCount = quota.OverageCount,
                HasQuota = quota.HasQuota,
            };
        }

        return quota;
    }

    private static long Floor(double value) => (long)Math.Clamp(Math.Floor(value), 0, long.MaxValue / 2.0);
}

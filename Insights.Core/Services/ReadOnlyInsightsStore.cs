using System.Globalization;
using System.Text.Json;
using vs_copilot_insights.Models;

namespace vs_copilot_insights.Services;

internal sealed record HistoryRead(IReadOnlyList<LocalSnapshot> Snapshots, string Status);

/// <summary>Reads existing extension files only. Never creates directories or writes state.</summary>
internal sealed class ReadOnlyInsightsStore(string directory, TimeProvider clock)
{
    public ReadOnlyInsightsStore() : this(LocalStoragePaths.DefaultDirectory, TimeProvider.System) { }

    public InsightsSettings LoadSettings()
    {
        string path = Path.Combine(directory, "settings.json");
        if (!File.Exists(path))
        {
            return new();
        }
        try
        {
            InsightsSettings settings = Read<InsightsSettings>(path) ?? throw new JsonException();
            // Fail closed on invalid saved configuration; never silently switch enterprise accounts.
            _ = GitHubHostConfiguration.Parse(settings.GitHubEnterpriseUri);
            if (!double.IsFinite(settings.CustomCreditLimit) || settings.CustomCreditLimit < 0 || settings.CustomCreditLimit > 10_000_000)
            {
                throw new JsonException();
            }
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            throw new InvalidOperationException("Saved Insights settings are invalid or unavailable. Open the tool window and save valid settings.");
        }
    }

    public HistoryRead LoadHistory(string hostname)
    {
        string path = LocalStoragePaths.ForHost(directory, "snapshots.json", hostname);
        if (!File.Exists(path))
        {
            return new([], "missing");
        }
        try
        {
            List<LocalSnapshot?> snapshots = Read<List<LocalSnapshot?>>(path) ?? throw new JsonException();
            DateTimeOffset now = clock.GetUtcNow();
            var valid = snapshots.Where(s => s is not null
                    && double.IsFinite(s.PremiumRemaining) && Math.Abs(s.PremiumRemaining) <= 10_000_000
                    && double.IsFinite(s.PremiumEntitlement) && s.PremiumEntitlement > 0 && s.PremiumEntitlement <= 10_000_000
                    && s.PremiumRemaining <= s.PremiumEntitlement
                    && DateTimeOffset.TryParse(s.Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
                    && time <= now && time >= now.AddDays(-365))
                .Select(s => s!)
                .OrderByDescending(s => DateTimeOffset.Parse(s.Timestamp, CultureInfo.InvariantCulture))
                .DistinctBy(s => DateTimeOffset.Parse(s.Timestamp, CultureInfo.InvariantCulture))
                .Take(UsageAnalytics.MaxSnapshots).ToList();
            // Only analyze the latest continuous entitlement/reset segment. History has no reset ID.
            int boundary = valid.Count;
            for (int i = 1; i < valid.Count; i++)
            {
                if (valid[i].PremiumEntitlement != valid[0].PremiumEntitlement
                    || valid[i].PremiumRemaining < valid[i - 1].PremiumRemaining)
                {
                    boundary = i;
                    break;
                }
            }
            valid = valid.Take(boundary).ToList();
            return new(valid, valid.Count == 0 ? "insufficient" : valid.Count < snapshots.Count ? "filtered" : "available");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new([], "unavailable");
        }
    }

    private static T? Read<T>(string path)
    {
        // Share-delete permits the extension's atomic rename while this process holds a read handle.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        const int maxBytes = 262_144;
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[4096];
        int count;
        while ((count = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + count > maxBytes)
            {
                throw new JsonException();
            }
            buffer.Write(chunk, 0, count);
        }
        return JsonSerializer.Deserialize<T>(buffer.ToArray());
    }
}

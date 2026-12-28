using System.Text.Json;
using vs_copilot_insights.Models;
using vs_copilot_insights.Services;

namespace Insights.Tests;

internal sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class TestDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "insights-tests-" + Guid.NewGuid().ToString("N"));
    public TestDirectory() => Directory.CreateDirectory(Path);
    public void Write<T>(string name, T value) => File.WriteAllText(System.IO.Path.Combine(Path, name), JsonSerializer.Serialize(value));
    public void Dispose() => Directory.Delete(Path, true);
}

internal sealed class FakeAccountProvider : ICopilotAccountProvider
{
    public int Calls;
    public Exception? Error;
    public async Task<CopilotUserData> GetCopilotUserDataAsync(string? enterpriseUri, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Calls);
        await Task.Delay(20, cancellationToken);
        if (Error is not null) { throw Error; }
        return new() { CopilotPlan = "pro", QuotaSnapshots = new() };
    }
}

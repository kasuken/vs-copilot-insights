using System.Runtime.CompilerServices;

// Keep the shared implementation private to the three application components.
[assembly: InternalsVisibleTo("vs_copilot_insights")]
[assembly: InternalsVisibleTo("Insights.Mcp")]
[assembly: InternalsVisibleTo("Insights.Tests")]

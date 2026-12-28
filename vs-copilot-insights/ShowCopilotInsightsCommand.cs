using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Commands;

namespace vs_copilot_insights;

/// <summary>Provides an explicit launch path for the retained tool window.</summary>
[VisualStudioContribution]
internal sealed class ShowCopilotInsightsCommand : Command
{
    public override CommandConfiguration CommandConfiguration => new("%vs_copilot_insights.ShowCopilotInsightsCommand.DisplayName%")
    {
        Icon = new(ImageMoniker.KnownValues.StatusInformation, IconSettings.IconAndText),
        Placements = [CommandPlacement.KnownPlacements.ExtensionsMenu],
    };

    public override async Task ExecuteCommandAsync(IClientContext context, CancellationToken cancellationToken)
    {
        await Extensibility.Shell().ShowToolWindowAsync<CopilotInsightsToolWindow>(activate: true, cancellationToken);
    }
}

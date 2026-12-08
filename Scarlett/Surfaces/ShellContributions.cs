using Scarlett.HostApi;
using Scarlett.Models;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The contribution points the shell fills from the registry (docs/modular-architecture.md, "Contribution registry"), with
    /// what their contributions carry. Scarlett's own tabs are registered on them at startup (ShellPage), the way plugins'
    /// will be.
    /// </summary>
    internal static class ShellContributions
    {
        /// <summary>The header's tabs. Visible for the settings (the Hide* settings hide Game Pass, the Store and Friends).</summary>
        public static readonly ContributionPoint<NavTab, ScarlettSettingsData> Tabs = new(ShellTabs.PointId);
    }

    /// <summary>nav.tab: a tab along the header, the screen it shows (its ID is the tab's) and its name.</summary>
    internal sealed record NavTab(ISurface Surface, string Label);
}

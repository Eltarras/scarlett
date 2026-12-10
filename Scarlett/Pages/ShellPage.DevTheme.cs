using Microsoft.UI.Xaml;
using Scarlett.Layout;
using Scarlett.Layout.Rendering;
using Scarlett.Services;
using System.Collections.Generic;
using System.Diagnostics;

namespace Scarlett.Pages
{
    // Development only: Home drawn from a bundled theme package other than Scarlett Default, and switched while Scarlett
    // runs (docs/layout-renderer.md, "The proof"). Nothing here runs unless a dev-theme file is in LocalState in a Debug
    // build (DevPreview.Theme); only Home is drawn again, the shell isn't rebuilt.
    public sealed partial class ShellPage
    {
        /// <summary>Home's parts by name, as the layouts place them.</summary>
        private readonly Dictionary<string, FrameworkElement> _homeParts;

        /// <summary>Home as drawn now (Scarlett Default's layout from start-up until a development theme is applied).</summary>
        private ArrangedHome _homeArranged;

        /// <summary>The package Home is drawn from now, or null for Scarlett Default.</summary>
        private string? _devTheme;

        /// <summary>Applies the package dev-theme names at start and listens for the file naming another.</summary>
        private void StartDevTheme()
        {
            if (!DevPreview.ThemeSwitching) return;
            DevPreview.ThemeFileChanged = name => DispatcherQueue.TryEnqueue(() => ApplyDevTheme(name, keepCursor: true));
            if (NotDefault(DevPreview.Theme) is string id) ApplyDevTheme(id, keepCursor: false);
        }

        /// <summary>F9, or LT + RT + X on Home: Scarlett Default and the dev-theme file's package (the list Home when it names none) in turn.</summary>
        private void ToggleDevTheme() =>
            ApplyDevTheme(_devTheme != null ? ThemeLoader.DefaultId : NotDefault(DevPreview.Theme) ?? HomeArrangement.DevListHome, keepCursor: true);

        private static string? NotDefault(string? id) => string.IsNullOrEmpty(id) || id == ThemeLoader.DefaultId ? null : id;

        /// <summary>
        /// Draws Home from the bundled package <paramref name="name"/> (Scarlett Default for an empty name). With
        /// <paramref name="keepCursor"/> the cursor, while it is on Home, is saved as the region it is on and the game it
        /// is on, and put back on the same game in the same region (or where the new layout starts). The package's token
        /// values are applied, or the player's own colours given back. A package that isn't bundled is logged and
        /// ignored; one that can't be drawn leaves Home on Scarlett Default, with the problems logged.
        /// </summary>
        private void ApplyDevTheme(string name, bool keepCursor)
        {
            string id = name.Length == 0 ? ThemeLoader.DefaultId : name;
            if (id == (_devTheme ?? ThemeLoader.DefaultId)) return;
            if (HomeArrangement.Bundled(id) == null)
            {
                DebugLogger.Log($"[Layout] theme: \"{id}\" isn't a theme package bundled with this build; ignored");
                return;
            }
            long started = Stopwatch.GetTimestamp();
            bool onHome = keepCursor && ShowingTab == _homeSurface && _zone is Zone.Content or Zone.Hero or Zone.Strip;
            var saved = _homeSurface.SaveCursor(_homeArranged.Layout);

            _homeArranged.Layout?.Dispose();
            var problems = new List<LayoutProblem>();
            _homeArranged = id == ThemeLoader.DefaultId
                ? HomeArrangement.Arrange(HomeView, _homeParts, RowHost)
                : HomeArrangement.ArrangeTheme(id, HomeView, _homeParts, RowHost, _homeSurface.Model, GameFields.Create(() => _homeFeed.PausedKey), problems);
            if (_homeArranged.Theme != null) PackageTokens.Apply(_homeArranged.Theme);
            else PackageTokens.RestoreDefault();
            _devTheme = _homeArranged.Theme is { } theme && theme.Id != ThemeLoader.DefaultId ? theme.Id : null;
            _homeSurface.UseLayout(_homeArranged);

            if (onHome)
            {
                var (zone, index) = _homeSurface.RestoreCursor(_homeArranged.Layout, saved.Region, saved.Index, saved.Item);
                SetZone(zone switch { HomeZone.Hero => Zone.Hero, HomeZone.Strip => Zone.Strip, _ => Zone.Content }, index);
            }
            else if (keepCursor)
            {
                // At start the shell shows its first tab later, which draws the cursor then.
                RefreshFocusVisuals();
            }

            foreach (var problem in problems) DebugLogger.Log("[Layout] " + problem);
            string applied = _devTheme ?? ThemeLoader.DefaultId;
            DebugLogger.Log($"[Layout] theme: {applied} applied in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms" +
                (applied != id ? $" (\"{id}\" couldn't be used: {problems.Count} problem{(problems.Count == 1 ? "" : "s")}, Scarlett Default drawn instead)" : ""));
        }
    }
}

using Microsoft.UI.Xaml;
using Scarlett.Layout;
using Scarlett.Layout.Rendering;
using Scarlett.Services;
using System.Collections.Generic;
using System.Diagnostics;

namespace Scarlett.Pages
{
    // Development only: the frame and Home drawn from a bundled theme package other than Scarlett Default, and switched
    // while Scarlett runs (docs/layout-renderer.md, "The proof"). Nothing here runs unless a dev-theme file is in
    // LocalState in a Debug build (DevPreview.Theme); only the frame and Home are drawn again, the rest of the shell
    // isn't rebuilt.
    public sealed partial class ShellPage
    {
        /// <summary>Home's parts by name, as the layouts place them.</summary>
        private readonly Dictionary<string, FrameworkElement> _homeParts;

        /// <summary>The frame's parts by name and the shell's own elements for its smart primitives by node type, as the shell's layouts place them.</summary>
        private readonly Dictionary<string, FrameworkElement> _shellParts, _shellSmart;

        /// <summary>The frame as drawn now, with Scarlett Default as loaded at start-up.</summary>
        private ArrangedShell _shellArranged;

        /// <summary>Home as drawn now (Scarlett Default's layout from start-up until a development theme is applied).</summary>
        private ArrangedHome _homeArranged;

        /// <summary>The package Home is drawn from now, or null for Scarlett Default.</summary>
        private string? _devTheme;

        /// <summary>Applies the package dev-theme names once the shell is first laid out, and listens for the file naming another.</summary>
        private void StartDevTheme()
        {
            if (!DevPreview.ThemeSwitching) return;
            DevPreview.ThemeFileChanged = name => DispatcherQueue.TryEnqueue(() => ApplyDevTheme(name, keepCursor: true));
            if (NotDefault(DevPreview.Theme) is not string id) return;
            // A theme's layouts are checked on screen once drawn, so the theme is applied once the frame has its size.
            void Apply(object sender, SizeChangedEventArgs e)
            {
                if (e.NewSize.Width <= 0 || e.NewSize.Height <= 0) return;
                ShellFrame.SizeChanged -= Apply;
                DispatcherQueue.TryEnqueue(() => ApplyDevTheme(id, keepCursor: false));
            }
            ShellFrame.SizeChanged += Apply;
        }

        /// <summary>F9: Scarlett Default and the dev-theme file's package (the list Home when it names none) in turn.</summary>
        private void ToggleDevTheme() =>
            ApplyDevTheme(_devTheme != null ? ThemeLoader.DefaultId : NotDefault(DevPreview.Theme) ?? HomeArrangement.DevListHome, keepCursor: true);

        private static string? NotDefault(string? id) => string.IsNullOrEmpty(id) || id == ThemeLoader.DefaultId ? null : id;

        /// <summary>
        /// Draws the frame and Home from the bundled package <paramref name="name"/> (Scarlett Default for an empty name),
        /// loaded once for both. The frame is the package's <c>shell.json</c>, or Scarlett Default's when it has none or
        /// its own can't be used; the cursor on the header stays on the button with the same ID, and the showing tab stays.
        /// With <paramref name="keepCursor"/> the cursor, while it is on Home, is saved as the region it is on and the game
        /// it is on, and put back on the same game in the same region (or where the new layout starts). The package's token
        /// values are applied, or the player's own colours given back. A package that isn't bundled is logged and
        /// ignored; one whose Home can't be drawn leaves Home on Scarlett Default, with the problems logged.
        /// </summary>
        private void ApplyDevTheme(string name, bool keepCursor)
        {
            string id = name.Length == 0 ? ThemeLoader.DefaultId : name;
            if (id == (_devTheme ?? ThemeLoader.DefaultId)) return;
            if (HomeArrangement.Bundled(id) is not { } package)
            {
                DebugLogger.Log($"[Layout] theme: \"{id}\" isn't a theme package bundled with this build; ignored");
                return;
            }
            long started = Stopwatch.GetTimestamp();
            bool onHome = keepCursor && ShowingTab == _homeSurface && !_focus.Cursor.InFrame;
            var saved = _homeSurface.SaveCursor();
            bool toDefault = id == ThemeLoader.DefaultId;
            var scarlettDefault = _shellArranged.ScarlettDefault;
            var loaded = toDefault ? scarlettDefault : (ThemeLoader.LoadAndValidate(package, HomeArrangement.Bundled) with { Device = scarlettDefault.Device });
            // Another package's load problems are logged once, here (Scarlett Default's were at start-up); the frame's and
            // Home's own follow.
            var problems = new List<LayoutProblem>();
            if (!toDefault) problems.AddRange(loaded.Problems);

            // The frame first, so the cursor's frame regions are the new ones before Home's are.
            _shellArranged.Layout?.Dispose();
            _shellArranged = ShellArrangement.ArrangeTheme(loaded, scarlettDefault, ShellFrame, _shellParts, _shellSmart, problems);
            MakeFocus(_shellArranged.Layout?.Plan);

            _homeArranged.Layout?.Dispose();
            var homeProblems = new List<LayoutProblem>();
            _homeArranged = toDefault
                ? HomeArrangement.Arrange(HomeView, _homeParts, RowHost, scarlettDefault)
                : HomeArrangement.ArrangeTheme(loaded, HomeView, _homeParts, RowHost, _homeSurface.Model, GameFields.Create(() => _homeFeed.PausedKey), homeProblems);
            // Home's problems start with the load's, which are in the list already.
            for (int i = toDefault ? 0 : loaded.Problems.Count; i < homeProblems.Count; i++) problems.Add(homeProblems[i]);
            if (_homeArranged.Theme != null) PackageTokens.Apply(_homeArranged.Theme);
            else PackageTokens.RestoreDefault(scarlettDefault.Theme);
            string? homeTheme = _homeArranged.Theme is { } theme && theme.Id != ThemeLoader.DefaultId ? theme.Id : null;
            bool ownFrame = !toDefault && _shellArranged.Kept == null;
            // The package counts as applied while either is drawn from it, so the next switch takes both back.
            _devTheme = homeTheme ?? (ownFrame ? id : null);
            _homeSurface.UseLayout(_homeArranged);
            // Home's regions are the new layout's now; the cursor is put back on them below, or where Home starts.
            if (ShowingTab == _homeSurface)
            {
                _focus.Redraw(_homeSurface.Focus);
                if (!onHome && !_focus.Cursor.InFrame && _focus.Start is { } start) _focus.Put(start);
            }

            if (onHome)
                CursorTo(_homeSurface.RestoreCursor(saved.Region, saved.Place, saved.Item));
            else
                RefreshFocusVisuals();

            foreach (var problem in problems) DebugLogger.Log("[Layout] " + problem);
            string applied = homeTheme ?? ThemeLoader.DefaultId;
            DebugLogger.Log($"[Layout] theme: {applied} applied in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms" +
                (applied != id ? $" (\"{id}\" couldn't be used for Home: {problems.Count} problem{(problems.Count == 1 ? "" : "s")}, Scarlett Default drawn instead)" : "") +
                (_shellArranged.Kept is { } kept ? $"; frame: Scarlett Default's, as {kept}" : ownFrame ? $"; frame: {id}'s" : ""));
        }
    }
}

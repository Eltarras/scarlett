using Scarlett.HostApi;
using Scarlett.Layout;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Holds the layout catalog to the code and the contract: each surface's feeds and actions are exactly its view
    /// model's, built the way that model's own tests build it, and the Required actions are surface-contracts.md's.
    /// Also checks that the Scarlett Default package in the repository loads and validates cleanly.
    /// </summary>
    public sealed class LayoutCatalogTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Scarlett.sln"))) dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        internal static string DefaultPackageFolder() => Path.Combine(RepoRoot(), "Scarlett", "Themes", ThemeLoader.DefaultId);

        // ── Scarlett Default ─────────────────────────────────────────────────

        [Fact]
        public void ScarlettDefaultLoadsAndValidatesWithNoProblems()
        {
            var package = new FolderPackageFiles(DefaultPackageFolder());
            var result = ThemeLoader.LoadAndValidate(package, id => id == ThemeLoader.DefaultId ? package : null);

            Assert.Empty(result.Problems.Select(p => p.ToString()));
            var theme = result.Theme!;
            Assert.Equal(ThemeLoader.DefaultId, theme.Id);
            Assert.Equal("Scarlett Default", theme.Packages[0].Manifest.Name);
            Assert.Single(theme.Packages);
            Assert.Equal(new[] { "home" }, theme.Layouts.Keys);
            Assert.Equal(LayoutCatalog.BuiltInTemplates.OrderBy(n => n), theme.BuiltInTemplates.OrderBy(n => n));
            Assert.Empty(theme.Templates);
            // No token values yet: the compiled tokens stay until the package's are applied.
            Assert.Empty(theme.Tokens);
        }

        // ── The catalog against the view models ──────────────────────────────

        private static string[] Sorted(IEnumerable<string> ids) => ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();

        private static void AssertSurface(string surface, SurfaceModel model, params SurfaceModel[] more)
        {
            var spec = LayoutCatalog.Surfaces[surface];
            Assert.Equal(Sorted(more.Prepend(model).SelectMany(m => m.FeedIds)), Sorted(spec.Feeds));
            Assert.Equal(Sorted(more.Prepend(model).SelectMany(m => m.ActionIds)), Sorted(spec.Actions.Select(a => a.Id)));
        }

        private static HomeViewModel HomeModel() =>
            new(() => new List<Game>(), () => new List<Game>(), () => 10, () => QuickResumePlacement.Row, _ => { }, _ => { }, () => { });

        private static LibraryViewModel LibraryModel()
        {
            var games = new List<Game>();
            var hidden = new List<Game>();
            var owned = new Dictionary<GameSource, List<StoreItem>>();
            var registry = new ContributionRegistry();
            LibraryCollections.Register(registry, LibraryCollections.Point, () => LibraryCatalog.Build(games, hidden, owned), () => new List<Game>(),
                () => hidden, _ => null, key => key);
            return new LibraryViewModel(registry, LibraryCollections.Point, () => LibraryCatalog.Build(games, hidden, owned), () => hidden,
                () => new List<(Game Game, AchievementGameSummary Summary)>(), () => 0, _ => { }, _ => { }, _ => { }, () => { }, _ => { }, () => { });
        }

        private static GamePageViewModel GamePageModel()
        {
            var registry = new ContributionRegistry();
            var point = new ContributionPoint<GamePageAction<string>, GamePageState>(GamePageViewModel.PointId);
            GamePageAction<string> Button(string id) => new(id, () => { });
            GamePageViewModel.AddBuiltInButtons(registry, point, Button(GamePageViewModel.ChooseStore), Button(GamePageViewModel.Options),
                Button(GamePageViewModel.PauseDownload), Button(GamePageViewModel.CancelDownload));
            return new GamePageViewModel(() => new List<LibraryEntry>(), _ => false, _ => false, () => false, () => { },
                GamePageViewModel.Buttons(registry, point));
        }

        private static LaunchViewModel LaunchModel() => new(() => null, () => false, () => false, _ => true);

        [Fact]
        public void EachSurfacesFeedsAndActionsAreExactlyItsViewModels()
        {
            AssertSurface("home", HomeModel());
            AssertSurface("library", LibraryModel());
            AssertSurface("game-pass", new GamePassViewModel(() => new List<StoreItem>(), () => new List<StoreItem>(),
                () => new Dictionary<string, List<string>>(), Array.Empty<string>(), () => false, () => true, () => new List<Game>(), title => title,
                _ => { }, _ => { }));
            AssertSurface("store", new StoreViewModel(() => new List<(string Title, List<StoreGame> Games)>(), () => false,
                new Dictionary<string, StoreGame>(), _ => Task.FromResult(new List<StoreGame>()), _ => { }, _ => { }));
            AssertSurface("friends", new FriendsViewModel(() => new List<Person>(), _ => { }, _ => { }));
            // The game page shows its loading screen behind it, so its layout has both models' IDs.
            AssertSurface("game-page", GamePageModel(), LaunchModel());
            // The media viewer is drawn from the game page's model.
            AssertSurface("media-viewer", GamePageModel());
            AssertSurface("settings", new SettingsViewModel());
            AssertSurface("game-menu", new GameMenuViewModel(() => new List<SuspendedGame>(), () => (JsonObject?)null, () => true, (_, _) => { }));
            AssertSurface("livingroom", new LivingRoomViewModel(() => Array.Empty<Game>(), () => 0UL, _ => { }, (_, _) => { }));
            AssertSurface("tour", new WelcomeTourViewModel(() => true, _ => true));

            // The shell has no view model yet: no feeds or actions, only parts.
            Assert.Empty(LayoutCatalog.Surfaces["shell"].Feeds);
            Assert.Empty(LayoutCatalog.Surfaces["shell"].Actions);
            Assert.Equal(new[] { "friends", "game-menu", "game-page", "game-pass", "home", "library", "livingroom", "media-viewer", "settings", "shell", "store", "tour" },
                Sorted(LayoutCatalog.Surfaces.Keys));
        }

        [Fact]
        public void EveryRequiredActionInTheContractIsMarkedSo()
        {
            // The actions tables of surface-contracts.md: | `id`, `id` | argument | does | Yes… or No |.
            var required = new HashSet<string>(StringComparer.Ordinal);
            var optional = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in File.ReadLines(Path.Combine(RepoRoot(), "docs", "surface-contracts.md")))
            {
                if (!line.StartsWith("| `", StringComparison.Ordinal)) continue;
                var cells = line.Split('|').Select(c => c.Trim()).ToArray();
                if (cells.Length != 6) continue;
                bool yes = cells[4].StartsWith("Yes", StringComparison.Ordinal);
                if (!yes && cells[4] != "No") continue;
                foreach (Match id in Regex.Matches(cells[1], "`([^`]+)`")) (yes ? required : optional).Add(id.Groups[1].Value);
            }
            Assert.NotEmpty(required);

            // The media viewer is the game page's model with only stepping required, so it is left out here.
            var actions = LayoutCatalog.Surfaces.Values.Where(s => s.Id != "media-viewer").SelectMany(s => s.Actions).ToList();
            Assert.Equal(Sorted(required), Sorted(actions.Where(a => a.Required).Select(a => a.Id)));
            foreach (var id in optional)
                Assert.Contains(actions, a => a.Id == id && !a.Required);

            // "Yes, with the strip or panel": only while Quick Resume's part is in the layout.
            Assert.Equal(
                new[] { "home.quick-resume.close", "home.quick-resume.next", "home.quick-resume.open", "home.quick-resume.previous" },
                Sorted(LayoutCatalog.Surfaces["home"].Actions.Where(a => a.RequiredWith == "home.quickResume").Select(a => a.Id)));
            Assert.Equal(new[] { "gamepage.media.next", "gamepage.media.previous" },
                Sorted(LayoutCatalog.Surfaces["media-viewer"].Actions.Where(a => a.Required).Select(a => a.Id)));
        }

        [Fact]
        public void APartsActionsAreItsSurfaces()
        {
            foreach (var surface in LayoutCatalog.Surfaces.Values)
                foreach (var part in surface.Parts.Values)
                    Assert.All(part.Carries, action => Assert.True(surface.HasAction(action), $"{part.Name} carries {action}, which {surface.Id} hasn't"));
            // A part is one surface's only.
            var names = LayoutCatalog.Surfaces.Values.SelectMany(s => s.Parts.Keys).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
        }

        [Fact]
        public void EveryPropertyNamedForATokenIsATokenOfThatKind()
        {
            // The type ramp, radii and durations the Theming code has, by the names design-tokens.md gives them.
            Assert.Equal(14, LayoutCatalog.Tokens.Count(t => t.Value == TokenKind.TypeSize));
            Assert.Equal(TokenKind.Color, LayoutCatalog.Tokens["accent"]);
            Assert.Equal(TokenKind.Radius, LayoutCatalog.Tokens["radiusXXL"]);
            Assert.Equal(TokenKind.Duration, LayoutCatalog.Tokens["durationSlow"]);
            Assert.Equal(TokenKind.Measure, LayoutCatalog.Tokens["homeRow.focusHeight"]);
            Assert.All(LayoutCatalog.TokenSections.Values, kind => Assert.Contains(kind, LayoutCatalog.Tokens.Values));
        }
    }
}

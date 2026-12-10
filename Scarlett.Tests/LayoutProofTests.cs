using Scarlett.Layout;
using Scarlett.Services;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The proof of docs/layout-renderer.md: the development package (Home as a list with a details pane) loads, validates
    /// and resolves cleanly, every Required action is in the cursor's reach in each Quick Resume position, the cursor walks
    /// it as its named moves say, and the same cursor fed Scarlett Default's layout makes today's moves.
    /// </summary>
    public sealed class LayoutProofTests
    {
        private const string DevId = "scarlett.dev.list-home";

        private static string DevPackageFolder() => Path.Combine(Path.GetDirectoryName(LayoutCatalogTests.DefaultPackageFolder())!, DevId);

        private static IPackageFiles? Find(string id) => id switch
        {
            ThemeLoader.DefaultId => new FolderPackageFiles(LayoutCatalogTests.DefaultPackageFolder()),
            DevId => new FolderPackageFiles(DevPackageFolder()),
            _ => null,
        };

        private static SurfaceLayoutResult DevHome()
        {
            var result = HomeLayout.BuildTheme(Find(DevId)!, Find);
            Assert.Empty(result.Problems.Select(p => p.ToString()));
            Assert.NotNull(result.Plan);
            return result;
        }

        private static LayoutPlan DefaultHome()
        {
            var result = HomeLayout.Build(new FolderPackageFiles(LayoutCatalogTests.DefaultPackageFolder()));
            Assert.Empty(result.Problems.Select(p => p.ToString()));
            return result.Plan!;
        }

        // ── The package ──────────────────────────────────────────────────────

        [Fact]
        public void TheDevelopmentPackageLoadsValidatesAndResolvesWithNoProblems()
        {
            var result = DevHome();
            var theme = result.Theme!;
            Assert.Equal(DevId, theme.Id);
            Assert.Equal(new[] { DevId, ThemeLoader.DefaultId }, theme.Packages.Select(p => p.Manifest.Id));
            Assert.False(HomeLayout.IsScarlettDefaults(result.Plan!, theme));
            Assert.Equal(new[] { "game-details-pane", "game-list-row" }, result.Plan!.Templates.Keys.OrderBy(k => k, StringComparer.Ordinal));
            // Everything else is inherited: Scarlett Default's built-in templates are still built in.
            Assert.Equal(LayoutCatalog.BuiltInTemplates.OrderBy(n => n), theme.BuiltInTemplates.OrderBy(n => n));

            // A different accent, through the tokens applied now; no token it sets waits for a later step.
            var tokens = TokenValues.From(theme.Tokens);
            Assert.Equal(0xFFFFB547u, tokens.Color("accent"));
            Assert.Empty(tokens.NotAppliedYet());
        }

        [Fact]
        public void ItsHomeIsAListOfGamesWithADetailsPaneAndQuickResume()
        {
            var plan = DevHome().Plan!;
            var list = plan.Find("games")!;
            Assert.Equal("list", list.Type);
            Assert.True(HomeLayout.IsGames(list));
            Assert.Equal(("home.games", "home.selected"), (list.Binds["items"], list.Binds["selected"]));
            Assert.Equal("game-list-row", list.Template);
            Assert.NotNull(list.Trailing);
            Assert.Equal("games", plan.FocusStart);

            var nodes = plan.Root.DescendantsAndSelf();
            var pane = Assert.Single(nodes, n => n.Type == "template");
            Assert.Equal(("game-details-pane", "home.hero"), (pane.Template, pane.Binds["data"]));
            Assert.Equal("home.hero", pane.When!.Feed);
            Assert.Single(nodes, n => n.When is { Feed: "home.hero", Not: true });

            // The parts it places, once each; the row, the hero's title lines and the jump label are left out.
            var placed = HomeLayout.Placed(plan);
            foreach (var part in new[] { HomeLayout.Buttons, HomeLayout.Stats, HomeLayout.Strip, HomeLayout.Dock, HomeLayout.Empty })
                Assert.Equal(1, placed[part]);
            foreach (var part in new[] { "carousel", HomeLayout.Source, HomeLayout.Title, HomeLayout.Meta, HomeLayout.Friends, HomeLayout.JumpLabel })
                Assert.Equal(0, placed[part]);
            // Home's code fits only Scarlett Default's hero stack.
            Assert.Null(plan.Find(HomeLayout.HeroStack));
        }

        [Fact]
        public void TheAppEmbedsTheDevelopmentPackageInDebugBuildsOnly()
        {
            string project = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(LayoutCatalogTests.DefaultPackageFolder()))!, "Scarlett.csproj"));
            int group = project.IndexOf("<ItemGroup Condition=\"'$(Configuration)' == 'Debug'\">", StringComparison.Ordinal);
            int item = project.IndexOf("<EmbeddedResource Include=\"Themes\\scarlett.dev.list-home\\**\\*.json\" LogicalName=\"Scarlett.Themes.scarlett.dev.list-home/%(RecursiveDir)%(Filename)%(Extension)\" />",
                StringComparison.Ordinal);
            Assert.True(group >= 0 && item > group, "The development package is embedded only in an ItemGroup for Debug builds.");
            Assert.True(project.IndexOf("</ItemGroup>", group, StringComparison.Ordinal) > item);
        }

        [Fact]
        public void ALayoutOtherThanScarlettDefaultsHasOnePlaceForItsGames()
        {
            var problems = new List<LayoutProblem>();
            var plan = new LayoutPlan("layouts/home.json", "home", "default", new PlanNode("layer", "$.variants.default"));
            HomeLayout.CheckOther(plan, problems);
            Assert.Contains(problems, p => p.IsError);

            problems.Clear();
            HomeLayout.CheckOther(DevHome().Plan!, problems);
            Assert.Empty(problems);
        }

        // ── Reach ────────────────────────────────────────────────────────────

        /// <summary>Which regions show: the strip or the panel only in their own position and with games in Quick Resume.</summary>
        private static Func<string, bool> Showing(QuickResumePlacement placement, bool cards = true) => id => id switch
        {
            "strip" => placement == QuickResumePlacement.Strip && cards,
            "dock" => placement == QuickResumePlacement.Dock && cards,
            _ => true,
        };

        private static readonly PadButton[] Directions = { PadButton.Up, PadButton.Down, PadButton.Left, PadButton.Right };

        [Theory]
        [InlineData("Row")]
        [InlineData("Strip")]
        [InlineData("Dock")]
        public void EveryRequiredActionIsOnARegionTheCursorReachesInEachQuickResumePosition(string position)
        {
            var placement = Enum.Parse<QuickResumePlacement>(position);
            var cursor = new HomeCursor(DevHome().Plan!);
            var showing = Showing(placement);
            var reached = new HashSet<PlanRegion>(ReferenceEqualityComparer.Instance) { cursor.Start! };
            var queue = new Queue<PlanRegion>(reached);
            bool header = false;
            while (queue.Count > 0)
            {
                var region = queue.Dequeue();
                foreach (var button in Directions)
                {
                    var step = HomeCursor.Step(region, button, moved: false, showing);
                    header |= step.Kind == CursorStepKind.Header;
                    if (step.Kind == CursorStepKind.Region && cursor.Region(step.Region!) is { } next && reached.Add(next)) queue.Enqueue(next);
                }
            }

            Assert.True(header, "The header is out of reach.");
            var carried = reached.SelectMany(r => r.Carries).ToHashSet(StringComparer.Ordinal);
            // Quick Resume's actions are needed where Quick Resume has a part of its own; in the row position its games are in the list.
            var required = LayoutCatalog.Surfaces["home"].Actions
                .Where(a => a.Required && (a.RequiredWith == null || placement != QuickResumePlacement.Row))
                .Select(a => a.Id).ToList();
            Assert.NotEmpty(required);
            Assert.All(required, action => Assert.True(carried.Contains(action), $"{action} is out of reach with Quick Resume in the {placement} position."));
            // Each region the cursor reaches stands for one of the shell's zones.
            Assert.All(reached, region => Assert.NotNull(cursor.ZoneOf(region)));
        }

        // ── The walk ─────────────────────────────────────────────────────────

        [Theory]
        [InlineData("Row")]
        [InlineData("Strip")]
        [InlineData("Dock")]
        public void TheCursorWalksTheDevelopmentLayoutAsItsMovesSay(string position)
        {
            var placement = Enum.Parse<QuickResumePlacement>(position);
            var cursor = new HomeCursor(DevHome().Plan!);
            var showing = Showing(placement);
            var games = cursor.Main!;
            Assert.Same(games, cursor.Start);
            Assert.Equal("games", games.Id);
            Assert.Equal(HomeZone.Content, cursor.ZoneOf(games));
            string Step(PlanRegion from, PadButton button, bool moved = false) => HomeCursor.Step(from, button, moved, showing).ToString();

            // Down the list to the Full library place: the list steps itself while the model moves; at the end it stays.
            Assert.Equal("next", cursor.Inside(games, PadButton.Down));
            Assert.Equal("stay", Step(games, PadButton.Down, moved: true));
            Assert.Equal("stay", Step(games, PadButton.Down));
            // And back up: at the first game Up leaves for the header.
            Assert.Equal("previous", cursor.Inside(games, PadButton.Up));
            Assert.Equal("stay", Step(games, PadButton.Up, moved: true));
            Assert.Equal("header", Step(games, PadButton.Up));
            Assert.Null(cursor.Inside(games, PadButton.Right));
            Assert.Equal("stay", Step(games, PadButton.Left));

            // Right to the buttons; Home moves between Play and Options itself.
            Assert.Equal("buttons", Step(games, PadButton.Right));
            var buttons = cursor.Region("buttons")!;
            Assert.Equal(HomeZone.Hero, cursor.ZoneOf(buttons));
            Assert.Null(cursor.Inside(buttons, PadButton.Right));
            Assert.Equal("games", Step(buttons, PadButton.Left));
            Assert.Equal("header", Step(buttons, PadButton.Up));
            Assert.Equal("stay", Step(buttons, PadButton.Right));

            // Down to Quick Resume (or back to the list when it is in the list) and back.
            switch (placement)
            {
                case QuickResumePlacement.Row:
                    Assert.Equal("games", Step(buttons, PadButton.Down));
                    break;
                case QuickResumePlacement.Strip:
                    Assert.Equal("strip", Step(buttons, PadButton.Down));
                    var strip = cursor.Region("strip")!;
                    Assert.Same(strip, cursor.For(HomeZone.Strip, dock: false));
                    Assert.Equal(("previous", "next"), (cursor.Inside(strip, PadButton.Left), cursor.Inside(strip, PadButton.Right)));
                    Assert.Equal("stay", Step(strip, PadButton.Right, moved: true));
                    Assert.Equal("stay", Step(strip, PadButton.Right));
                    Assert.Equal("games", Step(strip, PadButton.Left));
                    Assert.Equal("buttons", Step(strip, PadButton.Up));
                    Assert.Equal("stay", Step(strip, PadButton.Down));
                    break;
                case QuickResumePlacement.Dock:
                    Assert.Equal("dock", Step(buttons, PadButton.Down));
                    var dock = cursor.Region("dock")!;
                    Assert.Same(dock, cursor.For(HomeZone.Strip, dock: true));
                    Assert.Equal(("previous", "next"), (cursor.Inside(dock, PadButton.Up), cursor.Inside(dock, PadButton.Down)));
                    Assert.Equal("stay", Step(dock, PadButton.Down, moved: true));
                    Assert.Equal("stay", Step(dock, PadButton.Down));
                    Assert.Equal("buttons", Step(dock, PadButton.Up));
                    Assert.Equal("games", Step(dock, PadButton.Left));
                    break;
            }
            // With Quick Resume empty, Down from the buttons goes back to the list.
            Assert.Equal("games", HomeCursor.Step(buttons, PadButton.Down, false, Showing(placement, cards: false)).ToString());
        }

        // ── Scarlett Default's moves are today's ─────────────────────────────

        /// <summary>
        /// Today's moves, written by hand from HomeSurface's HomeInput (the row), HeroInput (the buttons) and StripInput
        /// (the strip and the panel), for a press the region can't use itself: the region it goes to, "header", or "stay".
        /// </summary>
        private static string Today(string from, PadButton button, QuickResumePlacement placement, bool cards, bool onGame)
        {
            bool strip = placement == QuickResumePlacement.Strip && cards, dock = placement == QuickResumePlacement.Dock && cards;
            return (from, button) switch
            {
                // HomeInput: Up goes to the strip when it shows, otherwise (SelectAboveRow) to the buttons, or to the
                // header on the Full library tile. Left and Right step along the row; Down does nothing.
                ("row", PadButton.Up) => strip ? "strip" : onGame ? "buttons" : "header",
                ("row", _) => "stay",
                // HeroInput: Up to the header; Down to the strip when it shows, otherwise the row; Right from the last
                // button to the panel when it shows; Left from Play does nothing.
                ("buttons", PadButton.Up) => "header",
                ("buttons", PadButton.Down) => strip ? "strip" : "row",
                ("buttons", PadButton.Right) => dock ? "dock" : "stay",
                ("buttons", _) => "stay",
                // StripInput, strip: Up as from the row (SelectAboveRow), Down to the row; Left and Right step along it.
                ("strip", PadButton.Up) => onGame ? "buttons" : "header",
                ("strip", PadButton.Down) => "row",
                ("strip", _) => "stay",
                // StripInput, panel: Up past the first card to the header, Down past the last to the row, Left to the buttons.
                ("dock", PadButton.Up) => "header",
                ("dock", PadButton.Down) => "row",
                ("dock", PadButton.Left) => "buttons",
                _ => "stay",
            };
        }

        /// <summary>
        /// The moves Scarlett Default's named moves can't express: while the row's pick is the Full library tile, Up from
        /// the row (with no strip) and from the strip goes to the header today, as the hero's buttons only open the
        /// Library then; the layout names the buttons, which are showing. Listed in docs/layout-renderer.md for step 4.
        /// </summary>
        private static bool Unexpressed(string from, PadButton button, QuickResumePlacement placement, bool cards, bool onGame) =>
            !onGame && button == PadButton.Up && (from == "strip" || from == "row" && !(placement == QuickResumePlacement.Strip && cards));

        public static IEnumerable<object[]> States() =>
            from placement in new[] { "Row", "Strip", "Dock" }
            from cards in new[] { true, false }
            from onGame in new[] { true, false }
            select new object[] { placement, cards, onGame };

        [Theory]
        [MemberData(nameof(States))]
        public void FedScarlettDefaultsLayoutTheCursorMakesTodaysMoves(string position, bool cards, bool onGame)
        {
            var placement = Enum.Parse<QuickResumePlacement>(position);
            var cursor = new HomeCursor(DefaultHome());
            Assert.Equal("row", cursor.Main!.Id);
            Assert.Equal(HomeZone.Content, cursor.ZoneOf(cursor.Main));
            Assert.Equal(("buttons", "strip", "dock"), (cursor.Buttons!.Id, cursor.Strip!.Id, cursor.Dock!.Id));
            Assert.Same(cursor.Main, cursor.Start);
            // Along each region's own axis, as Home steps today: the row and the strip across, the panel down.
            Assert.Equal(("previous", "next"), (cursor.Inside(cursor.Main, PadButton.Left), cursor.Inside(cursor.Main, PadButton.Right)));
            Assert.Equal(("previous", "next"), (cursor.Inside(cursor.Strip, PadButton.Left), cursor.Inside(cursor.Strip, PadButton.Right)));
            Assert.Equal(("previous", "next"), (cursor.Inside(cursor.Dock, PadButton.Up), cursor.Inside(cursor.Dock, PadButton.Down)));

            var showing = Showing(placement, cards);
            var regions = new List<PlanRegion> { cursor.Main, cursor.Buttons };
            // The cursor is on the strip or the panel only while it shows.
            if (placement == QuickResumePlacement.Strip && cards) regions.Add(cursor.Strip);
            if (placement == QuickResumePlacement.Dock && cards) regions.Add(cursor.Dock);
            var differ = new List<string>();
            foreach (var region in regions)
                foreach (var button in Directions)
                {
                    // A step the region takes itself keeps the cursor there, as today.
                    if (cursor.Inside(region, button) != null) Assert.Equal("stay", HomeCursor.Step(region, button, true, showing).ToString());
                    string today = Today(region.Id!, button, placement, cards, onGame);
                    string layout = HomeCursor.Step(region, button, false, showing).ToString();
                    if (Unexpressed(region.Id!, button, placement, cards, onGame))
                    {
                        Assert.Equal(("header", "buttons"), (today, layout));
                        differ.Add($"{region.Id} {button}");
                    }
                    else
                    {
                        Assert.True(today == layout, $"{region.Id} {button} ({placement}, cards {cards}, on a game {onGame}): today {today}, the layout {layout}");
                    }
                }
            // Only those moves differ, and only on the Full library tile.
            Assert.Equal(onGame, differ.Count == 0);
        }
    }
}

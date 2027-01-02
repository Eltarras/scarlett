using Scarlett.HostApi;
using Scarlett.Layout;
using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The player's own Xbox in the Library: what is kept of it, what shows, and how a game that is only on it behaves. Made-up consoles and games.</summary>
    public sealed class ConsoleGamesTests
    {
        private const string Me = "2533", Racer = "9NRACER00001", Quest = "9NQUEST00002";

        private static XboxConsole Console(string id, string power = "On", string? name = null) => new(id, name ?? "Room " + id, "XboxSeriesX", power, true, true);

        private static XboxInstalledApp Game(string? product, string? name) => new(product, name, true);

        private static XboxConsoles Consoles(params (XboxConsole Console, XboxInstalledApp[]? Apps)[] all) => new(all.Select(c => c.Console).ToArray(),
            all.Where(c => c.Apps != null).ToDictionary(c => c.Console.Id, c => (IReadOnlyList<XboxInstalledApp>)c.Apps!));

        private static ConsoleShelf Shelf(KeptConsoles? kept, ConsoleAccount state = ConsoleAccount.SignedIn, bool on = true, string? account = Me) =>
            ConsoleGames.Shelf(on, state, account, kept);

        private static string[] Names(ConsoleShelf shelf) => shelf.Games.Select(g => g.Item.Title).ToArray();

        // ── What is kept ────────────────────────────────────────────────

        [Fact]
        public void OnlyGamesAreListedAndEachOnce()
        {
            var kept = ConsoleGames.Merge(null, Me, Consoles(
                (Console("A"), [Game(Racer, "Night Racer"), new("9WAPP", "Video app", false), Game(null, "Old Disc"), Game(null, " ")]),
                (Console("B"), [Game(Racer.ToLowerInvariant(), "Night Racer"), Game(Quest, "Lost Quest")])));
            var shelf = Shelf(kept);

            Assert.Equal(new[] { "Night Racer", "Old Disc", "Lost Quest" }, Names(shelf));
            Assert.Equal("Room A +1", shelf.Games[0].Where);
            Assert.Equal("Room A, Room B", shelf.Games[0].Everywhere);
            Assert.Equal("", shelf.Games[1].Item.Id);
            Assert.All(shelf.Games, g => Assert.Equal("", g.Item.InstallUri ?? "")); // nothing here can install it
        }

        [Fact]
        public void AConsoleThatDoesntAnswerKeepsItsGamesAndOneThatIsGoneTakesThemAlong()
        {
            var before = ConsoleGames.Merge(null, Me, Consoles((Console("A"), [Game(Racer, "Night Racer")]), (Console("B"), [Game(Quest, "Lost Quest")])));

            Assert.Equal(new[] { "Night Racer", "Lost Quest" }, Names(Shelf(ConsoleGames.Merge(before, Me, Consoles((Console("A", "Off"), null), (Console("B"), [Game(Quest, "Lost Quest")]))))));
            Assert.Equal(new[] { "Lost Quest" }, Names(Shelf(ConsoleGames.Merge(before, Me, Consoles((Console("A"), []), (Console("B"), null)))))); // uninstalled there
            Assert.Equal(new[] { "Night Racer" }, Names(Shelf(ConsoleGames.Merge(before, Me, Consoles((Console("A"), null))))));
            Assert.Empty(ConsoleGames.Merge(before, "another account", Consoles((Console("A"), null))).Games);
        }

        [Fact]
        public void AnEmptyListCountsOnlyFromAConsoleThatIsOn()
        {
            Assert.True(XboxConsoleRemote.Tells(Console("A"), []));
            Assert.False(XboxConsoleRemote.Tells(Console("A", "ConnectedStandby"), []));
            Assert.True(XboxConsoleRemote.Tells(Console("A", "ConnectedStandby"), [Game(Racer, "Night Racer")]));
            Assert.False(XboxConsoleRemote.Tells(Console("A"), null));
        }

        [Fact]
        public void TheStoreIsAskedOncePerGameAndAgainInAnotherLanguage()
        {
            var now = Consoles((Console("A"), [Game(Racer, "Night Racer"), Game(Quest, "Quest"), Game(null, "Old Disc")]));
            var kept = ConsoleGames.Merge(null, Me, now);
            Assert.Equal(new[] { Racer, Quest }, ConsoleGames.ToAsk(kept, "en-US"));

            ConsoleGames.Take(kept, new[] { Racer, Quest }, [new StoreItem { Id = Quest, Title = "The Lost Quest™", CoverUrl = "https://art/quest" }], "en-US");
            kept = ConsoleGames.Merge(kept, Me, now);

            Assert.Empty(ConsoleGames.ToAsk(kept, "en-US")); // the one the store doesn't have included
            Assert.Equal(new[] { Racer, Quest }, ConsoleGames.ToAsk(kept, "ar"));
            Assert.Equal(new[] { "Night Racer", "The Lost Quest", "Old Disc" }, Names(Shelf(kept)));
            Assert.Equal("https://art/quest", Shelf(kept).Games[1].Item.CoverUrl);
        }

        [Theory]
        [InlineData("Night Racer 5", "Night Racer 5 Standard Edition", "Night Racer 5")]
        [InlineData("NR5", "Night Racer 5®", "Night Racer 5")]
        [InlineData("Night Racer 5", null, "Night Racer 5")]
        [InlineData("", "Night Racer 5", "Night Racer 5")]
        [InlineData("", null, null)]
        public void AGameHasTheStoresNameWithoutTheEdition(string console, string? store, string? shown) =>
            Assert.Equal(shown, ConsoleGames.NameOf(new KeptConsoleGame { Name = console, Title = store }));

        [Fact]
        public void TheKeptListComesBackFromItsFile()
        {
            var kept = ConsoleGames.Merge(null, Me, Consoles((Console("A"), [Game(Racer, "Night Racer")])));
            var json = JsonSerializer.Serialize(kept, ScarlettJsonContext.Default.KeptConsoles);
            var back = JsonSerializer.Deserialize(json, ScarlettJsonContext.Default.KeptConsoles)!;
            Assert.True(Shelf(kept).ShowsSame(Shelf(back)));
            Assert.Single(Shelf(back).Games);
        }

        // ── What shows ──────────────────────────────────────────────────

        [Fact]
        public void TurnedOffNothingShows()
        {
            var kept = ConsoleGames.Merge(null, Me, Consoles((Console("A"), [Game(Racer, "Night Racer")])));
            foreach (var state in Enum.GetValues<ConsoleAccount>())
                Assert.Equal(ConsoleShelf.None, Shelf(kept, state, on: false));
        }

        [Fact]
        public void TheTileShowsUnlessThereIsNoConsoleOrNobodyKnowsYet()
        {
            var some = ConsoleGames.Merge(null, Me, Consoles((Console("A"), null)));
            var none = ConsoleGames.Merge(null, Me, Consoles());

            Assert.True(Shelf(some).Tile);
            Assert.True(Shelf(some, ConsoleAccount.NoAnswer).Tile);
            Assert.False(Shelf(none).Tile);
            Assert.True(Shelf(null, ConsoleAccount.SignedOut, account: null).Tile);
            Assert.True(Shelf(null, ConsoleAccount.NoAnswer).Tile);
            Assert.False(Shelf(null).Tile); // asked for soon: it doesn't come and go
            Assert.False(Shelf(some, ConsoleAccount.NotKnown).Tile);
        }

        [Fact]
        public void GamesStayWhileXboxDoesntAnswerAndGoWithTheSignIn()
        {
            var kept = ConsoleGames.Merge(null, Me, Consoles((Console("A"), [Game(Racer, "Night Racer")])));
            Assert.Single(Shelf(kept, ConsoleAccount.NoAnswer).Games);
            Assert.Empty(Shelf(kept, ConsoleAccount.SignedOut, account: null).Games);
            Assert.Empty(Shelf(kept, account: "another account").Games);
        }

        [Fact]
        public void RemotePlayGoesStraightToOneConsoleAndToXboxsPageWithNoneKnown()
        {
            Assert.Equal(new[] { XboxConsoleRemote.WebTargetId }, ConsoleGames.RemotePlayRoutes([], "Xbox remote play").Select(r => r.TargetId));
            var routes = ConsoleGames.RemotePlayRoutes([new("A", "Living room"), new("B", "Bedroom")], "Xbox remote play");
            Assert.Equal(new[] { "Living room", "Bedroom" }, routes.Select(r => r.TargetName));
            Assert.All(routes, r => Assert.Null(r.Product)); // no game is started: the console is at its Home
        }

        // ── In the library ──────────────────────────────────────────────

        private static ConsoleGame OnXbox(string title, string id = Racer, string? consoleName = null) =>
            new(new StoreItem { Id = id, Title = title, Source = GameSource.Xbox, HeroUrl = "https://art/hero" }, consoleName ?? title, [new("A", "Living room")]);

        private static Game Here(string name, GameSource source, string? storeId = null) =>
            new() { Key = $"{source}:{name}".ToLowerInvariant(), Name = name, Source = source, SourceId = name, StoreId = storeId };

        private static List<LibraryEntry> Library(Game[] games, params ConsoleGame[] onConsoles) =>
            LibraryCatalog.Build(games, [], new Dictionary<GameSource, List<StoreItem>>(), onConsoles);

        [Fact]
        public void AGameAlsoHereStaysOneTitleThatPlaysHere()
        {
            var steam = Assert.Single(Library([Here("Night Racer", GameSource.Steam)], OnXbox("Night Racer Deluxe", consoleName: "Night Racer")));
            Assert.False(steam.OnConsoleOnly);
            Assert.NotNull(steam.OnConsole);
            Assert.Equal(new[] { GameSource.Steam }, steam.Sources);
            Assert.Null(steam.StoreArt);

            // By product, whatever it is called there.
            var xbox = Assert.Single(Library([Here("NR (Windows)", GameSource.Xbox, Racer.ToLowerInvariant())], OnXbox("Night Racer")));
            Assert.True(xbox.Installed);
            Assert.False(xbox.OnConsoleOnly);
        }

        [Fact]
        public void AGameOnlyOnTheXboxIsNotInstalledHere()
        {
            var entries = Library([Here("Alpha", GameSource.Steam)], OnXbox("Night Racer"));
            var only = Assert.Single(entries, e => e.OnConsoleOnly);

            // Everything that starts, freezes, updates, uninstalls or backs up goes by Games and Owned.
            Assert.Empty(only.Games);
            Assert.Empty(only.Owned);
            Assert.Null(only.Primary);
            Assert.False(only.Installed);
            Assert.False(LibraryCatalog.InInstalledView(only));
            Assert.Equal(new[] { GameSource.Xbox }, only.Sources);
            Assert.Equal("https://art/hero", only.StoreArt!.HeroUrl);
            Assert.Equal(new[] { "Alpha" }, LibraryCatalog.FilterAndSort(entries, "", false, null, LibrarySort.Recent, _ => null).Select(e => e.Name));
        }

        [Fact]
        public void AHiddenGameStaysHidden() =>
            Assert.Empty(LibraryCatalog.Build([], [Here("Night Racer", GameSource.Steam)], new Dictionary<GameSource, List<StoreItem>>(), [OnXbox("Night Racer")]));

        // ── Its routes and its page ─────────────────────────────────────

        [Fact]
        public void AGameOnlyOnTheXboxIsStreamedFromThereAndMayBeInTheCloud()
        {
            var title = StreamTitles.From(Library([], OnXbox("Night Racer")).Single(), null)!;
            Assert.True(title.IsGame);
            Assert.Equal(new[] { Racer }, title.XboxProductIds);

            // Not answered yet: the console it was on last time, which is asked again as the stream starts.
            var before = Assert.Single(XboxConsoleRemote.Routes(title, null, "Remote play"));
            Assert.Equal(("A", Racer, false), (before.TargetId, before.Product, before.Detected));
            var now = Assert.Single(XboxConsoleRemote.Routes(title, Consoles((Console("A"), [Game(Racer, "Night Racer")])), "Remote play"));
            Assert.Equal(("A", Racer, true), (now.TargetId, now.Product, now.Detected));
        }

        [Fact]
        public void AGameKnownToTheXboxByNameAloneIsFoundThere()
        {
            var title = StreamTitles.From(Library([], OnXbox("Old Disc", id: "")).Single(), null)!;
            Assert.Empty(title.XboxProductIds);
            Assert.True(Assert.Single(XboxConsoleRemote.Routes(title, Consoles((Console("A"), [Game(null, "Old Disc")]), (Console("B"), [])), "Remote play")).Detected);
        }

        [Fact]
        public void AGameHereKeepsItsProducts()
        {
            var title = StreamTitles.From(Library([Here("Night Racer", GameSource.Steam)], OnXbox("Night Racer")).Single(), null)!;
            Assert.Empty(title.XboxProductIds);
        }

        private static GamePageViewModel Page(List<LibraryEntry> entries, List<string> pressed)
        {
            var registry = new ContributionRegistry();
            var point = new ContributionPoint<GamePageAction<string>, GamePageState>(GamePageViewModel.PointId);
            GamePageAction<string> Button(string id) => new(id, () => pressed.Add(id));
            GamePageViewModel.AddBuiltInButtons(registry, point, Button(GamePageViewModel.ChooseStore), Button(GamePageViewModel.Options),
                Button(GamePageViewModel.PauseDownload), Button(GamePageViewModel.CancelDownload), Button(GamePageViewModel.Update));
            GamePageViewModel.AddStreamButtons(registry, point, Button(GamePageViewModel.StreamNow), Button(GamePageViewModel.PlayOn));
            return new GamePageViewModel(() => entries, _ => false, _ => false, () => false, () => pressed.Add(GamePageViewModel.Primary),
                GamePageViewModel.Buttons(registry, point), GamePageLayoutTests.DefaultGamePage());
        }

        private static StreamRoute Route(string id, bool detected) =>
            new(PlayRoute.XboxConsole, id, id, detected ? RouteReach.Detected : RouteReach.Attemptable, Racer);

        [Fact]
        public void ItsPageStreamsWithTheMainButtonAndHasNoOptions()
        {
            var entries = Library([], OnXbox("Night Racer"));
            var page = Page(entries, new List<string>());
            page.Open(entries[0], null, null);

            Assert.Equal(CopyState.OnConsole, page.Current!.State);
            Assert.Null(page.LaunchGame);
            Assert.Null(page.VersionItem);
            Assert.Equal(GamePageButton.NotAvailable, page.MainButton);

            page.ShowStreams(new[] { Route("B", false), Route("A", false) }, null); // off: worth trying all the same, on the one that has it
            Assert.Equal((GamePageButton.Stream, "A"), (page.MainButton, page.MainRoute!.TargetId));
            page.ShowStreams(new[] { Route("B", true), Route("A", false) }, null);
            Assert.Equal("B", page.MainRoute!.TargetId);
            Assert.Equal(new[] { GamePageViewModel.Primary, GamePageViewModel.ChooseStore, GamePageViewModel.PlayOn }, page.Actions); // one Stream button
        }

        [Fact]
        public void TheStoresStillSellItForThisDevice()
        {
            var entries = Library([], OnXbox("Night Racer"));
            var product = new StoreGame { Key = "nightracer", Title = "Night Racer" };
            product.Offers.Add(new StoreOffer { Source = GameSource.Steam, Price = 20 });
            var page = Page(entries, new List<string>());
            page.Open(entries[0], product, null);

            Assert.Equal(new[] { CopyState.OnConsole, CopyState.NotOwned }, page.Copies.Select(c => c.State));
            page.Run(GamePageViewModel.SelectCopy, 1);
            Assert.Equal(GamePageButton.Buy, page.MainButton);
            Assert.Contains(GamePageViewModel.Options, page.Actions);
        }

        [Fact]
        public void AGameHereHasNoCopyOnTheXbox()
        {
            var entries = Library([Here("Night Racer", GameSource.Steam)], OnXbox("Night Racer"));
            var page = Page(entries, new List<string>());
            page.Open(entries[0], null, null);
            page.ShowStreams(new[] { Route("A", true) }, null);
            Assert.Equal(new[] { CopyState.Installed }, page.Copies.Select(c => c.State));
            Assert.Equal(GamePageButton.Play, page.MainButton);
            Assert.Contains(GamePageViewModel.StreamNow, page.Actions);
        }

        // ── The app's side, as written ──────────────────────────────────

        private static string Source(params string[] path) => File.ReadAllText(Path.Combine([LayoutCatalogTests.RepoRoot(), "Scarlett", .. path])).Replace("\r\n", "\n");

        private static string[] Callers(string call) => Directory.EnumerateFiles(Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(d => d is "bin" or "obj"))
            .Where(f => File.ReadAllText(f).Contains(call)).Select(f => Path.GetFileName(f)!).OrderBy(f => f, StringComparer.Ordinal).ToArray();

        [Fact]
        public void TheConsolesAreAskedForOnlyOnceTheLibraryShows()
        {
            Assert.Equal(new[] { "LibrarySurface.Streaming.cs", "WindowPage.xaml.cs" }, Callers("XboxConsoleShelf.LookSoon("));
            Assert.Equal(new[] { "XboxConsoleShelf.cs" }, Callers("StreamRoutes.ReadConsolesAsync("));
            Assert.Contains("public void Activate() => LookAtConsoles();", Source("Surfaces", "Library", "LibrarySurface.cs"));
        }

        /// <summary>The window has the Library's list too: it asks once that shows and when a section of it is picked, and not for its other pages.</summary>
        [Fact]
        public void TheWindowAsksForTheConsolesOnlyWhileItsListOfGamesShows()
        {
            var window = Source("Pages", "WindowPage.xaml.cs");
            int Times(string text) => window.Split(text).Length - 1;
            Assert.Equal(1, Times("XboxConsoleShelf."));
            Assert.Contains("if (_listShows) XboxConsoleShelf.LookSoon();", window);
            Assert.Equal(3, Times("LookAtConsoles()")); // itself, once the page is loaded, and a picked section
            Assert.Contains("Loaded += (_, _) => { GamesView.Focus(FocusState.Programmatic); LookAtConsoles(); };", window);
            Assert.Contains("            FillGames();\n            LookAtConsoles();\n", window);

            // The list counts as showing only past the point where every other page has left FillGames.
            Assert.Equal(1, Times("_listShows = true;"));
            Assert.Equal(1, Times("_listShows = false;"));
            var fill = window[window.IndexOf("private void FillGames()", StringComparison.Ordinal)..];
            int gone = fill.IndexOf("_listShows = false;", StringComparison.Ordinal), shows = fill.IndexOf("_listShows = true;", StringComparison.Ordinal);
            fill = fill[..fill.IndexOf("\n        }", StringComparison.Ordinal)];
            Assert.InRange(gone, 0, shows);
            Assert.InRange(shows, gone, fill.Length);
            Assert.True(fill.LastIndexOf("return;", StringComparison.Ordinal) < shows);
        }

        [Fact]
        public void OutsideTheExperimentalChannelNothingIsReadOrShown()
        {
            var shelf = Source("Services", "Streaming", "XboxConsoleShelf.cs");
            Assert.Contains("private static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.ConsoleLibrary) && StreamRoutes.Settings.XboxConsoles;", shelf);
            Assert.Contains("if (On) _ = Task.Run(TakeAsync);", shelf);
            Assert.Contains("if (!On) { Publish(); return; }", shelf);
            Assert.Contains("var state = !on || XboxFriends.XuidUnreadable", shelf);
        }

        [Fact]
        public void SigningOutForgetsTheConsolesOnceTheSignInIsGone()
        {
            var friends = Source("Services", "Library", "XboxFriends.cs");
            var signOut = friends[friends.IndexOf("public static void SignOut()", StringComparison.Ordinal)..];
            signOut = signOut[..signOut.IndexOf("\n        }", StringComparison.Ordinal)];
            Assert.True(signOut.IndexOf("SetAsync(XuidSecret, null)", StringComparison.Ordinal) < signOut.IndexOf("XboxConsoleShelf.Forget()", StringComparison.Ordinal));
        }
    }
}

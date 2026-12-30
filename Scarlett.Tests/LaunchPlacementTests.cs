using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Where the loading screen is while a game starts, against windows that only take notes.</summary>
    public sealed class LaunchPlacementTests
    {
        private static readonly IntPtr Main = 1, Surface = 2, Steam = 10, SteamQuestion = 11, Epic = 20, Game = 30, Browser = 40;

        private sealed class Desk : ILaunchWindows
        {
            public bool CanOpen = true, OnScreen = true, Fits = true, Cloaked, MayPutUp = true;
            public bool InSurface, SurfaceShown, MainOnTop, Locked;
            public IntPtr Behind;
            public readonly HashSet<IntPtr> Closed = new(), OnTop = new();
            public readonly List<string> Done = new();

            public IntPtr Main => LaunchPlacementTests.Main;
            public IntPtr Surface => InSurface ? LaunchPlacementTests.Surface : IntPtr.Zero;
            public bool SurfaceOnScreen => InSurface && SurfaceShown && OnScreen;
            public bool SurfaceFits => Fits;
            public IntPtr Foreground { get; set; } = LaunchPlacementTests.Main;
            public DateTime Now { get; set; } = new(2026, 12, 30, 18, 0, 0, DateTimeKind.Utc);

            public bool OpenSurface() { if (CanOpen) { InSurface = true; SurfaceShown = false; } return CanOpen; }
            public void CloseSurface() { InSurface = SurfaceShown = false; Behind = IntPtr.Zero; }
            public void ShowSurface() { SurfaceShown = Fits = true; Behind = IntPtr.Zero; Done.Add("show"); }
            public void HideSurface() => SurfaceShown = false;
            public void PutSurfaceBehind(IntPtr window) => Behind = window;
            public void KeepMainOnTop(bool on) => MainOnTop = on;
            public void LockForeground(bool locked) => Locked = locked;
            public void SetTopmost(IntPtr window, bool topmost) { if (topmost) OnTop.Add(window); else OnTop.Remove(window); }
            public void BringToFront(IntPtr window) { Foreground = window; Done.Add($"front {window}"); }
            public void TakeFront() { Foreground = Main; Cloaked = false; Done.Add("take front"); }
            public bool PutUp(IntPtr window) { OnTop.Add(window); if (MayPutUp) Foreground = window; return MayPutUp; }
            public void LetDown(IntPtr window) { OnTop.Remove(window); Done.Add($"down {window}"); }
            public void PushBack(IEnumerable<IntPtr> windows) { foreach (var w in windows) { OnTop.Remove(w); Done.Add($"push {w}"); } }
            public void RaiseOverCover(IntPtr window) => Done.Add($"raise {window}");
            public bool IsAlive(IntPtr window) => !Closed.Contains(window);
            public bool IsCloaked(IntPtr window) => Cloaked;
            public bool SameProgram(IntPtr a, IntPtr b) => a != IntPtr.Zero && a / 10 == b / 10 && a > 9;
            public void KeepQuickMenuOnTop() { }
            public void PlaceChanged() { }

            /// <summary>What has the screen: exactly one thing, whatever happened before.</summary>
            public string Screen => OnTop.Count > 0 ? $"launcher {OnTop.Min()}" : SurfaceShown && Behind == IntPtr.Zero ? "loading" : MainOnTop ? "loading in main"
                : Behind != IntPtr.Zero ? $"game {Behind}" : "free";
        }

        private readonly Desk _desk = new();
        private readonly LaunchPlacement _screen;

        public LaunchPlacementTests() => _screen = new LaunchPlacement(_desk);

        private static readonly IntPtr[] None = Array.Empty<IntPtr>();

        private void Keep(params IntPtr[] launchers) => _screen.Keep(launchers, launchers, IntPtr.Zero);

        private void After(double seconds) => _desk.Now += TimeSpan.FromSeconds(seconds);

        [Fact]
        public void EveryPlaceHasOneOwnerOfTheScreen()
        {
            var owners = Enum.GetValues<LaunchPlace>().Select(place => LaunchTable.Of(place).Front).ToList();
            Assert.Equal(owners.Count, owners.Distinct().Count());
        }

        [Fact]
        public void OnlyTheScreenItselfIsRaisedAndHasTheWholePad()
        {
            foreach (var place in Enum.GetValues<LaunchPlace>())
            {
                var row = LaunchTable.Of(place);
                Assert.Equal(place == LaunchPlace.Shown, row.Raise);
                Assert.False(row.Pad && row.OnlyY);
            }
            Assert.True(LaunchTable.Of(LaunchPlace.Launcher).OnlyY);
        }

        [Fact]
        public void NothingIsMovedWhileWindowsOrALauncherHasTheScreen()
        {
            foreach (var place in new[] { LaunchPlace.BehindPrompt, LaunchPlace.Launcher, LaunchPlace.Gone })
            {
                var row = LaunchTable.Of(place);
                Assert.False(row.Raise || row.PushBack || row.BringGameBack);
            }
        }

        [Theory]
        [InlineData(nameof(LaunchDoing.GettingReady), true)]
        [InlineData(nameof(LaunchDoing.WithTheStore), true)]
        [InlineData(nameof(LaunchDoing.Starting), true)]
        [InlineData(nameof(LaunchDoing.Updating), false)]
        [InlineData(nameof(LaunchDoing.NeedsYou), false)]
        public void AnUpdateAndAQuestionTakeAsLongAsTheyTake(string doing, bool counts) =>
            Assert.Equal(counts, LaunchTable.Counts(Enum.Parse<LaunchDoing>(doing)));

        [Fact]
        public void AGameThatHandsOverToAnOpenLauncherGetsLonger()
        {
            Assert.Equal(LaunchTable.GoneToALauncher, LaunchTable.GoneFor(launcherOpenBefore: true, TimeSpan.FromSeconds(4)));
            Assert.Equal(LaunchTable.Gone, LaunchTable.GoneFor(launcherOpenBefore: true, TimeSpan.FromMinutes(1))); // it ran, and ended
            Assert.Equal(LaunchTable.Gone, LaunchTable.GoneFor(launcherOpenBefore: false, TimeSpan.FromSeconds(4)));
        }

        [Fact]
        public void OnlyAStartThePlayerLeftIsStillWatched()
        {
            Assert.True(LaunchTable.StillWatched(asked: true, LaunchEnd.Left, app: false));
            Assert.False(LaunchTable.StillWatched(asked: false, LaunchEnd.Left, app: false)); // cancelled before anything was asked for
            Assert.False(LaunchTable.StillWatched(asked: true, LaunchEnd.Left, app: true));
            foreach (var end in new[] { LaunchEnd.Up, LaunchEnd.Failed, LaunchEnd.NoWindow })
                Assert.False(LaunchTable.StillWatched(asked: true, end, app: false));
        }

        [Fact]
        public void AStartCoversEverythingAndItsEndLeavesNothingBehind()
        {
            _screen.Open();
            Assert.Equal((LaunchPlace.Shown, "loading"), (_screen.Place, _desk.Screen));
            Keep(Steam);
            Assert.Contains($"push {Steam}", _desk.Done);
            Assert.Contains($"raise {Surface}", _desk.Done);
            _screen.Close();
            Assert.Equal((LaunchPlace.Gone, "free", false, false), (_screen.Place, _desk.Screen, _desk.Locked, _desk.InSurface));
        }

        [Fact]
        public void WithoutAWindowOfItsOwnTheMainOneStaysOnTop()
        {
            _desk.CanOpen = false;
            _screen.Open();
            Assert.Equal(("loading in main", true), (_desk.Screen, _desk.Locked));
            Keep();
            Assert.Contains($"raise {Main}", _desk.Done);
            _screen.Close();
            Assert.Equal(("free", false), (_desk.Screen, _desk.Locked));
        }

        [Fact]
        public void AnAppMayAlwaysTakeTheFront()
        {
            _desk.CanOpen = false;
            _screen.Open(holdFront: false);
            Assert.False(_desk.Locked);
        }

        [Fact]
        public void ALauncherShownHasTheScreenUntilThePlayerComesBack()
        {
            _screen.Open();
            Assert.True(_screen.Show(Steam));
            Assert.Equal((LaunchPlace.Launcher, $"launcher {Steam}", false), (_screen.Place, _desk.Screen, _desk.Locked));
            _desk.Done.Clear();
            Keep(Steam, Epic);
            Assert.Empty(_desk.Done); // nothing raised, nothing pushed away
            _screen.Return(takeFront: true);
            Assert.Equal((LaunchPlace.Shown, "loading", Main), (_screen.Place, _desk.Screen, _desk.Foreground));
            Assert.True(_screen.BeenBackFrom(Steam));
        }

        [Fact]
        public void AWindowThatIsGoneIsntShown()
        {
            _screen.Open();
            _desk.Closed.Add(Steam);
            Assert.False(_screen.Show(Steam));
            Assert.Equal("loading", _desk.Screen);
        }

        [Fact]
        public void AShownWindowIsHelpedToTheFrontForAShortWhile()
        {
            _screen.Open();
            _desk.MayPutUp = false;
            _screen.Show(Steam);
            After(1.5);
            Assert.True(_screen.LookAtLauncher()); // Scarlett still in front isn't the player coming back
            _desk.MayPutUp = true;
            After(0.35);
            Assert.True(_screen.LookAtLauncher());
            Assert.Equal(Steam, _desk.Foreground);
        }

        [Fact]
        public void ScarlettInFrontAfterwardsIsThePlayerComingBack()
        {
            _screen.Open();
            _screen.Show(Steam);
            _screen.LookAtLauncher();
            _desk.Foreground = Main;
            After(0.35);
            Assert.True(_screen.LookAtLauncher()); // too soon to be that
            After(1);
            Assert.False(_screen.LookAtLauncher());
            Assert.Equal("loading", _desk.Screen);
        }

        [Fact]
        public void AnotherProgramInFrontOfAShownLauncherChangesNothing()
        {
            _screen.Open();
            _screen.Show(Steam);
            _screen.LookAtLauncher();
            _desk.Foreground = Browser;
            After(20);
            Assert.True(_screen.LookAtLauncher());
            _desk.Foreground = IntPtr.Zero; // Windows between two windows
            Assert.True(_screen.LookAtLauncher());
            Assert.Equal(LaunchPlace.Launcher, _screen.Place);
        }

        [Fact]
        public void AQuestionTheShownLauncherOpensComesUpWithItAndGoesWithIt()
        {
            _screen.Open();
            _screen.Show(Steam);
            _screen.LookAtLauncher();
            _desk.Foreground = SteamQuestion;
            _screen.LookAtLauncher();
            Assert.True(_screen.IsPutUp(SteamQuestion));
            _screen.Return(takeFront: true);
            Assert.Empty(_desk.OnTop);
            Assert.False(_screen.IsPutUp(SteamQuestion));
            Assert.True(_screen.BeenBackFrom(SteamQuestion));
        }

        [Fact]
        public void ALauncherThatClosesBringsTheScreenBack()
        {
            _screen.Open();
            _screen.Show(Steam);
            _desk.Closed.Add(Steam);
            Assert.False(_screen.LookAtLauncher());
            Assert.Equal("loading", _desk.Screen);
        }

        [Fact]
        public void TheScreenGoesBelowWindowsPromptAndBack()
        {
            _screen.Open();
            _screen.PromptOpened();
            _screen.Prompt(true);
            Assert.Equal((LaunchPlace.BehindPrompt, "free", false), (_screen.Place, _desk.Screen, _desk.InSurface));
            _screen.Prompt(false); // the player went elsewhere, and it still waits
            Assert.Equal("loading", _desk.Screen);
            _screen.Prompt(true);
            _screen.PromptAnswered();
            Assert.Equal((LaunchPlace.Shown, "loading"), (_screen.Place, _desk.Screen));
        }

        [Fact]
        public void HiddenBehindThePromptTheScreenComesForwardAfterIt()
        {
            _screen.Open();
            _screen.Prompt(true);
            _desk.Cloaked = true; // Xbox mode
            _screen.PromptAnswered();
            Assert.Equal((Main, "loading"), (_desk.Foreground, _desk.Screen));
        }

        [Fact]
        public void BackFromALauncherWhileWindowsAsksTheScreenStaysBelowThePrompt()
        {
            _screen.Open();
            _screen.Show(Steam);
            _screen.Prompt(true);
            Assert.Equal(LaunchPlace.Launcher, _screen.Place);
            _desk.Done.Clear();
            _screen.Return(takeFront: true);
            Assert.Equal(LaunchPlace.BehindPrompt, _screen.Place);
            Assert.DoesNotContain("take front", _desk.Done);
        }

        [Fact]
        public void HomeHasTheScreenWhileTheStartGoesOn()
        {
            _screen.Open();
            _desk.Foreground = Steam; // has the front under the loading screen, which never takes it
            _screen.Leave(home: true);
            Assert.Equal((LaunchPlace.Away, "free", Main, false), (_screen.Place, _desk.Screen, _desk.Foreground, _desk.Locked));
            _screen.ComeBack();
            Assert.Equal((LaunchPlace.Shown, "loading"), (_screen.Place, _desk.Screen));
        }

        [Fact]
        public void ALauncherThatComesOverHomeIsSentBackOnce()
        {
            _screen.Open();
            _screen.Leave(home: true);
            _desk.Foreground = Steam;
            Keep(Steam);
            Assert.Equal(Main, _desk.Foreground);
            _desk.Foreground = Steam; // it insists, or the player went to it
            Keep(Steam);
            Assert.Equal(Steam, _desk.Foreground);
        }

        [Fact]
        public void TheLauncherThePlayerWentToFromHomeStays()
        {
            _screen.Open();
            _screen.Leave(home: true);
            _desk.Foreground = Steam;
            _screen.WentToLauncher();
            _desk.Done.Clear();
            Keep(Steam);
            Assert.Equal(Steam, _desk.Foreground);
            Assert.Empty(_desk.Done);
        }

        [Fact]
        public void NothingIsMovedWhileThePlayerIsInAnotherProgram()
        {
            _screen.Open();
            _desk.Foreground = Browser;
            _screen.Leave(home: false);
            _desk.Done.Clear();
            _screen.Keep(new[] { Steam }, new[] { Steam }, Game);
            Assert.Equal((Browser, "free"), (_desk.Foreground, _desk.Screen));
            Assert.Empty(_desk.Done);
        }

        [Fact]
        public void TheGameComesToTheFrontFromHomeAndNotOverAnotherProgram()
        {
            _screen.Open();
            _screen.Leave(home: true);
            Assert.True(_screen.HandOver(Game));
            Assert.Equal(Game, _desk.Foreground);

            _screen.Open();
            _screen.Leave(home: true);
            _desk.Foreground = Browser; // opened from Home meanwhile
            Assert.False(_screen.HandOver(Game));
            Assert.Equal((Browser, LaunchPlace.Gone), (_desk.Foreground, _screen.Place));
        }

        [Fact]
        public void AGameThatTookTheFrontItselfHasIt()
        {
            _screen.Open();
            _screen.Leave(home: true);
            _desk.Foreground = Game;
            Assert.True(_screen.HandOver(Game, ours: true));
            Assert.Equal(Game, _desk.Foreground);
        }

        [Fact]
        public void LeavingAShownLauncherPutsItDown()
        {
            _screen.Open();
            _screen.Show(Steam);
            _desk.Foreground = Browser;
            _screen.Leave(home: false);
            Assert.Equal((LaunchPlace.Away, "free", Browser), (_screen.Place, _desk.Screen, _desk.Foreground));
            Assert.False(_screen.Show(Epic)); // only from the loading screen
        }

        [Fact]
        public void AGameThatMinimisesItselfIsBroughtBackWithTheScreenBehindIt()
        {
            _screen.Open();
            _screen.Keep(None, None, Game);
            Assert.Equal((LaunchPlace.BehindGame, $"game {Game}", Game), (_screen.Place, _desk.Screen, _desk.Foreground));
            _desk.Done.Clear();
            Keep(Steam);
            Assert.Equal(new[] { $"push {Steam}" }, _desk.Done); // nothing covers the game again
        }

        [Fact]
        public void ALauncherOverThatGameIsCoveredAgain()
        {
            // Before, the loading screen stayed out of the way for the rest of the start, and launchers covered it.
            _screen.Open();
            _screen.Keep(None, None, Game);
            _desk.Foreground = Steam;
            Keep(Steam);
            Assert.Equal(LaunchPlace.BehindGame, _screen.Place); // for a moment only: it may be passing by
            Keep(Steam);
            Assert.Equal((LaunchPlace.Shown, "loading"), (_screen.Place, _desk.Screen));
        }

        [Fact]
        public void TheScreenIsBackOnceThatGamesWindowIsGone()
        {
            _screen.Open();
            _screen.Keep(None, None, Game);
            _desk.Closed.Add(Game);
            Keep();
            Assert.Equal("loading", _desk.Screen);
        }

        [Fact]
        public void HiddenByXboxModeTheMainWindowTakesOver()
        {
            _screen.Open();
            _desk.OnScreen = false;
            _desk.Cloaked = true;
            _desk.Foreground = Steam;
            Keep(Steam);
            Assert.Equal(("loading in main", Main), (_desk.Screen, _desk.Foreground));
            // Once for each launcher: one that insists isn't fought with.
            _desk.Cloaked = true;
            _desk.Foreground = Steam;
            Keep(Steam);
            Assert.Equal(Steam, _desk.Foreground);
            // And its own window, which Windows hides, isn't tried again.
            _screen.Show(Steam);
            _screen.Return(takeFront: true);
            Assert.Equal("loading in main", _desk.Screen);
        }

        [Fact]
        public void TheScreenFollowsTheDisplaysSize()
        {
            _screen.Open();
            _desk.Done.Clear();
            Keep();
            Assert.DoesNotContain("show", _desk.Done);
            _desk.Fits = false;
            Keep();
            Assert.Contains("show", _desk.Done);
        }

        [Fact]
        public void TheGameGetsTheScreenAfterTheLauncherIsLetDown()
        {
            _screen.Open();
            _screen.Show(Steam);
            _desk.Done.Clear();
            _screen.HandOver(Game);
            // The other way round, the launcher would land above the game.
            Assert.Equal(new[] { $"down {Steam}", $"front {Game}" }, _desk.Done);
            Assert.Equal((LaunchPlace.Gone, "free", false), (_screen.Place, _desk.Screen, _desk.Locked));
        }

        [Fact]
        public void TheNextStartRemembersNothingOfTheLast()
        {
            _screen.Open();
            _screen.Show(Steam);
            _screen.Return(takeFront: false);
            _screen.Close();
            _screen.Open();
            Assert.False(_screen.BeenBackFrom(Steam));
            Assert.Equal((LaunchPlace.Shown, "loading"), (_screen.Place, _desk.Screen));
        }

        [Fact]
        public void FromEveryPlaceEveryOtherIsReachedWhole()
        {
            var ways = new Dictionary<LaunchPlace, Action>
            {
                [LaunchPlace.Shown] = () => { _screen.Return(false); _screen.PromptAnswered(); },
                [LaunchPlace.BehindPrompt] = () => { _screen.Return(false); _screen.Prompt(true); },
                [LaunchPlace.BehindGame] = () => { _screen.Return(false); _screen.PromptAnswered(); _screen.Keep(None, None, Game); },
                [LaunchPlace.Launcher] = () => _screen.Show(Steam),
            };
            var screens = new Dictionary<LaunchPlace, string>
            {
                [LaunchPlace.Shown] = "loading", [LaunchPlace.BehindPrompt] = "free", [LaunchPlace.BehindGame] = $"game {Game}", [LaunchPlace.Launcher] = $"launcher {Steam}",
            };
            _screen.Open();
            foreach (var from in ways)
                foreach (var to in ways)
                {
                    from.Value();
                    to.Value();
                    Assert.True((to.Key, screens[to.Key]) == (_screen.Place, _desk.Screen), $"{from.Key} to {to.Key}: {_screen.Place}, {_desk.Screen}");
                }
        }
    }
}

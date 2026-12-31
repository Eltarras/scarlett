using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.MouseControls;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>A button that clicks one spot in a game: where it clicks, what is saved, and the order of the click.</summary>
    public sealed class ClickSpotTests
    {
        private static readonly DesktopControlsSettings Desktop = new();
        private static readonly AimArea Window = new(100, 50, 1280, 720);

        [Fact]
        public void TheSpotStaysAtTheSamePlaceAtAnotherResolution()
        {
            // The middle of a Skip button at three quarters across and nine tenths down.
            var spot = ClickSpot.At(Window, 100 + 960, 50 + 648)!.Value;
            Assert.Equal((1060, 698), ClickSpot.Pixel(Window, spot));
            Assert.Equal((1440, 972), ClickSpot.Pixel(new AimArea(0, 0, 1920, 1080), spot));
        }

        [Theory]
        [InlineData(100, 50)]
        [InlineData(1379, 769)]
        [InlineData(733, 411)]
        public void ThePixelThatWasPointedAtIsTheOneClicked(int x, int y) =>
            Assert.Equal((x, y), ClickSpot.Pixel(Window, ClickSpot.At(Window, x, y)!.Value));

        [Theory]
        [InlineData(99, 300)]
        [InlineData(300, 49)]
        [InlineData(1380, 300)]
        [InlineData(300, 770)]
        public void APointerOutsideTheGameSetsNoSpot(int x, int y) => Assert.Null(ClickSpot.At(Window, x, y));

        [Fact]
        public void AWindowWithoutASizeSetsNoSpot() => Assert.Null(ClickSpot.At(new AimArea(0, 0, 0, 0), 0, 0));

        [Fact]
        public void TheClickNeverLeavesTheWindow()
        {
            Assert.Equal((1379, 769), ClickSpot.Pixel(Window, (1, 1)));
            Assert.Equal((100, 50), ClickSpot.Pixel(Window, (0, 0)));
        }

        [Fact]
        public void ADamagedOrHalfSavedSpotCountsAsNotSet()
        {
            Assert.Null(ClickSpot.Of(new DesktopFunction { Mouse = "spotleft" }));
            Assert.Null(ClickSpot.Of(new DesktopFunction { Mouse = "spotleft", SpotX = 0.5 }));
            Assert.Null(ClickSpot.Of(new DesktopFunction { Mouse = "spotleft", SpotX = 0.5, SpotY = 1.5 }));
            Assert.Null(ClickSpot.Of(new DesktopFunction { Mouse = "spotleft", SpotX = -0.1, SpotY = 0.5 }));
            Assert.Equal((0.25, 0.75), ClickSpot.Of(new DesktopFunction { Mouse = "spotleft", SpotX = 0.25, SpotY = 0.75 }));
        }

        [Fact]
        public void TheSpotReachesTheOutputAndIsSavedWithTheGame()
        {
            var game = MouseLayouts.With(new GameMouseControls { Layout = "city" }, Desktop, GamepadInputId.X, ClickSpot.With("spotright", (0.25, 0.75)));
            var saved = JsonSerializer.Deserialize<GameMouseControls>(JsonSerializer.Serialize(game))!;
            var runs = DesktopMap.Get(MouseLayouts.Resolve(saved, Desktop), GamepadInputId.X);
            Assert.Equal("spotright", runs.Mouse);
            Assert.Equal((0.25, 0.75), ClickSpot.Of(runs));
        }

        [Fact]
        public void AnotherSpotIsAChange()
        {
            var first = ClickSpot.With("spotleft", (0.1, 0.1));
            var second = ClickSpot.With("spotleft", (0.1, 0.2));
            Assert.False(MouseLayouts.Same(first, second));
            Assert.False(DesktopMap.Same(first, second));
            Assert.True(DesktopMap.Same(first, first.Copy()));
        }

        [Fact]
        public void OnlyGamesOfferIt()
        {
            Assert.Contains("spotleft", MouseLayouts.MouseFunctions);
            Assert.Contains("spotright", MouseLayouts.MouseFunctions);
            Assert.DoesNotContain("spotleft", DesktopMap.MouseFunctions);
            Assert.DoesNotContain("spotright", DesktopMap.MouseFunctions);
        }

        [Fact]
        public void TheGameSeesThePointerArriveThenTheClickThenThePointerGoesBack()
        {
            var click = new SpotClick();
            click.Start(1, (500, 400), (20, 30), now: 10);
            Assert.Equal(1, click.Button);
            Assert.Equal((20, 30), click.From);
            Assert.Equal(SpotStep.None, click.Step(10.01));
            Assert.Equal(SpotStep.Down, click.Step(10.05));
            Assert.Equal(SpotStep.None, click.Step(10.08));
            Assert.Equal(SpotStep.Up, click.Step(10.12));
            Assert.Equal(SpotStep.None, click.Step(10.13));
            Assert.True(click.Running);
            Assert.Equal(SpotStep.Back, click.Step(10.17));
            Assert.False(click.Running);
            Assert.Equal(SpotStep.None, click.Step(11));
        }

        [Fact]
        public void ALateTickStillHoldsTheClickForAWhile()
        {
            var click = new SpotClick();
            click.Start(0, (500, 400), (20, 30), now: 10);
            Assert.Equal(SpotStep.Down, click.Step(12));
            Assert.Equal(SpotStep.None, click.Step(12.01));
            Assert.Equal(SpotStep.Up, click.Step(12.07));
        }

        [Fact]
        public void APointerMovedBeforeTheClickIsWaitedForOnce()
        {
            var click = new SpotClick();
            click.Start(0, (500, 400), (20, 30), now: 10);
            Assert.Equal(SpotStep.Down, click.Step(10.05));
            Assert.False(click.StillThere(520, 400));
            Assert.True(click.WaitAgain(10.05));
            Assert.Equal(SpotStep.None, click.Step(10.08));
            Assert.Equal(SpotStep.Down, click.Step(10.1));
            // Moved again: no more waiting, the click goes on as always.
            Assert.False(click.WaitAgain(10.1));
            Assert.True(click.Running);
            Assert.Equal(SpotStep.Up, click.Step(10.17));
            Assert.Equal(SpotStep.Back, click.Step(10.22));
            // The next click may wait again.
            click.Start(0, (500, 400), (20, 30), now: 20);
            click.Step(20.05);
            Assert.True(click.WaitAgain(20.05));
        }

        [Fact]
        public void StoppedWhileWaitingAgainNoMouseButtonIsDown()
        {
            var click = new SpotClick();
            click.Start(0, (500, 400), (20, 30), now: 10);
            click.Step(10.05);
            click.WaitAgain(10.05);
            Assert.False(click.Cancel());
            Assert.False(click.Running);
        }

        [Fact]
        public void StoppedHalfwayTheMouseButtonIsLetGoOnlyWhenItIsDown()
        {
            var click = new SpotClick();
            Assert.False(click.Cancel());
            click.Start(0, (500, 400), (20, 30), now: 10);
            Assert.False(click.Cancel());
            Assert.False(click.Running);
            click.Start(0, (500, 400), (20, 30), now: 10);
            click.Step(10.05);
            Assert.True(click.Cancel());
            Assert.False(click.Cancel());
            click.Start(0, (500, 400), (20, 30), now: 10);
            click.Step(10.05);
            click.Step(10.15);
            Assert.False(click.Cancel());
        }

        private const uint Menu = 0x10, View = 0x20, X = 0x4000, Y = 0x8000;

        [Fact]
        public void NothingIsSetUntilThePlayerChoseTo()
        {
            var setup = new SpotSetup();
            Assert.False(setup.Active);
            Assert.Equal(SpotSetupStep.None, setup.Update(X, Menu, View, now: 1, out uint button));
            Assert.Equal(0u, button);
            Assert.Equal(SpotSetupStep.None, setup.Update(Menu | X, Menu, View, now: 2, out _));
        }

        [Fact]
        public void AfterChoosingTheNextButtonGetsTheSpotAndOnlyThatOne()
        {
            var setup = new SpotSetup();
            setup.Start(now: 10);
            Assert.Equal(SpotSetupStep.None, setup.Update(0, Menu, View, 11, out _));
            Assert.Equal(SpotSetupStep.Button, setup.Update(X, Menu, View, 12, out uint button));
            Assert.Equal(X, button);
            setup.End();
            Assert.Equal(SpotSetupStep.None, setup.Update(Y, Menu, View, 13, out _));
        }

        [Fact]
        public void ARefusedButtonLeavesItWaitingForAnother()
        {
            var setup = new SpotSetup();
            setup.Start(now: 10);
            Assert.Equal(SpotSetupStep.Button, setup.Update(X, Menu, View, 12, out _));
            Assert.True(setup.Active);
            Assert.Equal(SpotSetupStep.Button, setup.Update(Y, Menu, View, 13, out uint button));
            Assert.Equal(Y, button);
        }

        [Fact]
        public void MenuCancelsAlsoTogetherWithAButton()
        {
            var setup = new SpotSetup();
            setup.Start(now: 10);
            Assert.Equal(SpotSetupStep.Cancelled, setup.Update(Menu | X, Menu, View, 11, out uint button));
            Assert.Equal(0u, button);
            Assert.False(setup.Active);
        }

        [Fact]
        public void ItStopsWaitingAfterAWhile()
        {
            var setup = new SpotSetup();
            setup.Start(now: 10);
            Assert.Equal(SpotSetupStep.None, setup.Update(0, Menu, View, 10 + SpotSetup.Seconds - 0.1, out _));
            Assert.Equal(SpotSetupStep.Cancelled, setup.Update(0, Menu, View, 10 + SpotSetup.Seconds, out _));
            Assert.False(setup.Active);
        }

        [Fact]
        public void ViewSwitchesToRemovingAndBack()
        {
            var setup = new SpotSetup();
            setup.Start(now: 10);
            Assert.False(setup.Removing);
            Assert.Equal(SpotSetupStep.Switched, setup.Update(View, Menu, View, 11, out uint button));
            Assert.Equal(0u, button);
            Assert.True(setup.Active);
            Assert.True(setup.Removing);
            Assert.Equal(SpotSetupStep.Button, setup.Update(X, Menu, View, 12, out button));
            Assert.Equal(X, button);
            Assert.Equal(SpotSetupStep.Switched, setup.Update(View, Menu, View, 13, out _));
            Assert.False(setup.Removing);
        }

        [Fact]
        public void ChoosingToSetASpotNeverStartsWithRemoving()
        {
            var setup = new SpotSetup();
            setup.Start(now: 10);
            setup.Update(View, Menu, View, 11, out _);
            Assert.Equal(SpotSetupStep.Cancelled, setup.Update(Menu, Menu, View, 12, out _));
            setup.Start(now: 20);
            Assert.False(setup.Removing);
        }

        [Fact]
        public void ARefusalOrASwitchGivesTheWholeWaitAgain()
        {
            var setup = new SpotSetup();
            setup.Start(now: 10);
            setup.Update(View, Menu, View, 30, out _);
            Assert.Equal(SpotSetupStep.None, setup.Update(0, Menu, View, 50, out _));
            setup.Again(now: 50);
            Assert.Equal(SpotSetupStep.None, setup.Update(0, Menu, View, 79, out _));
            Assert.Equal(SpotSetupStep.Cancelled, setup.Update(0, Menu, View, 80, out _));
        }

        [Fact]
        public void ViewUndoesOnceWhileTheMessageShows()
        {
            var undo = new SpotUndo();
            Assert.False(undo.Take(View, View, 1)); // nothing was set yet
            undo.Start(now: 10);
            Assert.False(undo.Take(X, View, 11));
            Assert.True(undo.Take(View, View, 12));
            Assert.False(undo.Take(View, View, 12.5));
        }

        [Fact]
        public void AfterTheMessageViewIsItselfAgain()
        {
            var undo = new SpotUndo();
            undo.Start(now: 10);
            Assert.True(undo.Open(10 + SpotUndo.Seconds - 0.1));
            Assert.False(undo.Take(View, View, 10 + SpotUndo.Seconds));
            undo.Start(now: 20);
            undo.End();
            Assert.False(undo.Take(View, View, 21));
        }

        [Fact]
        public void UndoingAMovePutsTheSpotBackWhereItWas()
        {
            var first = MouseLayouts.With(new GameMouseControls { Layout = "city" }, Desktop, GamepadInputId.Y, ClickSpot.With(ClickSpot.Right, (0.25, 0.75)));
            var own = first.Map[GamepadInputId.Y].Copy();
            var moved = MouseLayouts.With(first, Desktop, GamepadInputId.Y, ClickSpot.With(ClickSpot.Right, (0.5, 0.5)));
            var undone = MouseLayouts.With(moved, Desktop, GamepadInputId.Y, own);
            Assert.True(MouseLayouts.Same(own, MouseLayouts.Get(undone, Desktop, GamepadInputId.Y)));
        }

        [Fact]
        public void RemovingASpotPutsTheLayoutsFunctionBack()
        {
            var layout = new GameMouseControls { Layout = "city" };
            var set = MouseLayouts.With(layout, Desktop, GamepadInputId.A, ClickSpot.With("spotleft", (0.5, 0.5)));
            var removed = MouseLayouts.With(set, Desktop, GamepadInputId.A, null);
            Assert.True(MouseLayouts.Same(MouseLayouts.Get(layout, Desktop, GamepadInputId.A), MouseLayouts.Get(removed, Desktop, GamepadInputId.A)));
            Assert.Equal(0, MouseLayouts.ChangeCount(removed, Desktop));
        }

        [Fact]
        public void ItKeepsARightClickAndNeverTakesTheMouseClickAway()
        {
            Assert.Null(SpotSetup.FunctionFor(DesktopMap.Mouse(DesktopMap.LeftClick)));
            Assert.Equal("spotright", SpotSetup.FunctionFor(ClickSpot.With("spotright", (0.1, 0.1))));
            Assert.Equal("spotleft", SpotSetup.FunctionFor(ClickSpot.With("spotleft", (0.1, 0.1))));
            Assert.Equal("spotleft", SpotSetup.FunctionFor(DesktopMap.Key('B')));
            Assert.Equal("spotleft", SpotSetup.FunctionFor(DesktopMap.Nothing));
        }

        [Fact]
        public void APointerMovedByHandDuringTheClickStaysWhereItIs()
        {
            var click = new SpotClick();
            click.Start(0, (500, 400), (20, 30), now: 10);
            Assert.True(click.StillThere(501, 399));
            Assert.False(click.StillThere(540, 400));
        }
    }
}

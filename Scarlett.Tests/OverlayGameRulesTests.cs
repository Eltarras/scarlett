using Scarlett.Models;
using Scarlett.Services;
using System.IO;
using Xunit;

namespace Scarlett.Tests;

public class OverlayGameRulesTests
{
    private static DesktopFacts Window(string? program, string windowClass = "SomeClass", bool fullScreen = false) =>
        new() { ProcessId = 1000, ProgramPath = program == null ? null : @"C:\Programs\" + program, WindowClass = windowClass, FullScreen = fullScreen };

    private static OverlayFront For(DesktopFacts facts, bool libraryApp = false) => OverlayGameRules.For(facts, libraryApp);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_library_game_counts_full_screen_or_in_a_window(bool fullScreen) =>
        Assert.Equal(OverlayFront.Game, For(Window("hades.exe", fullScreen: fullScreen) with { KnownGame = "Hades" }));

    [Fact]
    public void A_library_game_counts_whatever_program_it_runs_as() =>
        Assert.Equal(OverlayFront.Game, For(Window("chrome.exe") with { KnownGame = "A browser game" }));

    [Fact]
    public void An_unknown_program_counts_only_full_screen()
    {
        Assert.Equal(OverlayFront.Game, For(Window("indie.exe", fullScreen: true)));
        Assert.Equal(OverlayFront.Other, For(Window("indie.exe")));
    }

    [Theory]
    [InlineData("explorer.exe", "Progman")]
    [InlineData("explorer.exe", "WorkerW")]
    [InlineData("chrome.exe", "Chrome_WidgetWin_1")]
    [InlineData("vlc.exe", "Qt5QWindowIcon")]
    [InlineData("steamwebhelper.exe", "SDL_app")]
    [InlineData("xboxpcapp.exe", "WinUIDesktopWin32WindowClass")]
    [InlineData("recomplauncher.exe", "Tauri Window")]
    [InlineData("systemsettings.exe", "ApplicationFrameWindow")]
    [InlineData("lockapp.exe", "Windows.UI.Core.CoreWindow")]
    public void The_desktop_and_apps_do_not_count_even_over_the_whole_screen(string program, string windowClass) =>
        Assert.Equal(OverlayFront.Other, For(Window(program, windowClass, fullScreen: true)));

    [Fact]
    public void An_app_of_the_library_does_not_count_full_screen() =>
        Assert.Equal(OverlayFront.Other, For(Window("player.exe", fullScreen: true), libraryApp: true));

    [Fact]
    public void A_game_streamed_with_Moonlight_counts()
    {
        Assert.Equal(OverlayFront.Game, For(Window("Moonlight.exe", fullScreen: true)));
        Assert.Equal(OverlayFront.Other, For(Window("Moonlight.exe")));
    }

    [Theory]
    [InlineData(false, false, OverlayFront.Game)]
    [InlineData(true, false, OverlayFront.Other)]
    // A stream from an Xbox or the cloud is an app in Edge, but a game is played in it.
    [InlineData(true, true, OverlayFront.Game)]
    internal void A_library_app_counts_only_when_it_is_a_stream(bool isApp, bool stream, OverlayFront front)
    {
        var entry = new Game { Name = "Halo", IsApp = isApp };
        var facts = Window("msedge.exe", "Chrome_WidgetWin_1", fullScreen: true) with { KnownGame = OverlayGameRules.PlayedName(entry, stream) };
        Assert.Equal(front, For(facts, libraryApp: isApp));
    }

    [Fact]
    public void Nothing_from_the_library_is_no_known_game() => Assert.Null(OverlayGameRules.PlayedName(null, stream: false));

    [Fact]
    public void The_overlay_asks_whether_the_entry_is_a_stream() =>
        // OverlayService needs Windows, so its code is read.
        Assert.Contains("OverlayGameRules.PlayedName(entry, entry != null && Streaming.StreamSession.IsStream(entry))",
            File.ReadAllText(Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett", "Services", "OverlayService.cs")));

    [Fact]
    public void A_program_that_cannot_be_read_counts_only_full_screen()
    {
        Assert.Equal(OverlayFront.Game, For(Window(null, fullScreen: true)));
        Assert.Equal(OverlayFront.Other, For(Window(null)));
    }

    [Theory]
    [InlineData("gamebar.exe", "ApplicationFrameWindow")]
    [InlineData("scarlettwidget.exe", "Windows.UI.Core.CoreWindow")]
    [InlineData("startmenuexperiencehost.exe", "Windows.UI.Core.CoreWindow")]
    [InlineData("shellexperiencehost.exe", "Windows.UI.Core.CoreWindow")]
    [InlineData("shellhost.exe", "ControlCenterWindow")]
    [InlineData("shellhost.exe", "ShellUXFrameWindowClass")]
    [InlineData("explorer.exe", "XamlExplorerHostIslandWindow")]
    public void What_comes_and_goes_over_a_game_is_passing(string program, string windowClass) =>
        Assert.Equal(OverlayFront.Passing, For(Window(program, windowClass, fullScreen: true)));

    [Fact]
    public void Nothing_in_front_is_passing() =>
        Assert.Equal(OverlayFront.Passing, For(new DesktopFacts()));

    [Theory]
    // A game in front: always.
    [InlineData(OverlayFront.Game, false, false, true)]
    [InlineData(OverlayFront.Game, true, true, true)]
    // Game Bar or Start: only over a game that is still there.
    [InlineData(OverlayFront.Passing, true, false, true)]
    [InlineData(OverlayFront.Passing, false, false, false)]
    // The desktop or an app: only beside a game that is in view on another screen.
    [InlineData(OverlayFront.Other, true, false, false)]
    [InlineData(OverlayFront.Other, true, true, true)]
    [InlineData(OverlayFront.Other, false, true, false)]
    [InlineData(OverlayFront.Other, false, false, false)]
    internal void Playing_follows_the_game(OverlayFront front, bool gameUp, bool otherScreen, bool playing) =>
        Assert.Equal(playing, OverlayGameRules.Playing(front, gameUp, otherScreen));
}

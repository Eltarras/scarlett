using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.WindowsUpdates;
using Scarlett.Theming;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    // Restart and Shut down in the menu while Windows' updates wait for a restart (WindowsRestart). Everything is asked in the
    // menu itself, so nothing comes up over a game.
    internal sealed partial class GameMenuSurface
    {
        /// <summary>
        /// The question with the updates in it: Update and restart, or for Shut down Update and shut down (A) and Shut down as it
        /// always was (X), after which the updates go on waiting. It names what closes: the game under the menu and the
        /// suspended ones. False when nothing is waiting, and the plain question is asked.
        /// </summary>
        private bool MenuAskUpdates(UpdateRestartWay way)
        {
            if (!WindowsUpdateService.RestartPending) return false;
            var games = WindowsRestart.Games();
            var game = !_menuHome ? _menuGame : null;
            var names = games.Select(g => g.Name).ToList();
            if (game != null && games.All(g => g.Key != game.Key)) names.Insert(0, game.Name);
            var text = new List<string> { L10n.Get("WindowsHasUpdatesToFinish") + " " + L10n.Get("UpdateCanTakeMinutes") };
            if (names.Count > 0) text.Add(L10n.Format("WindowsRestartCloses0", string.Join(", ", names)));
            if (WindowsUpdateTexts.Rest() is { Length: > 0 } rest) text.Add(rest);
            var keys = games.Select(g => g.Key).ToList();
            AskInMenu(L10n.Get(way == UpdateRestartWay.Restart ? "RestartTheDevice" : "ShutDownTheDevice"), string.Join("\n\n", text), WindowsUpdateTexts.Yes(way),
                () => _ = MenuFinishUpdatesAsync(way, keys, game, force: false), names.Count > 0 ? Palette.Danger : null,
                way == UpdateRestartWay.ShutDown ? (L10n.Get("ShutDown"), () => { HideGameMenu(); PowerActions.ShutDown(); }) : null);
            return true;
        }

        private async Task MenuFinishUpdatesAsync(UpdateRestartWay way, IReadOnlyCollection<string> named, Game? game, bool force)
        {
            int open = _menuOpenId;
            var result = await WindowsRestart.FinishAsync(way, named, game?.Key, force, name => ShowToast(L10n.Format("Closing0", name), NoticeKind.Working),
                before: () =>
                {
                    bool same = _menuOpen && open == _menuOpenId;
                    // Back in the game since: it isn't ended under the player.
                    if (game != null && !same) return false;
                    // The menu goes first: it thaws a frozen game, which could otherwise hold Windows up as it closes apps.
                    if (_menuOpen) HideGameMenu();
                    return true;
                });
            bool here = _menuOpen && open == _menuOpenId;
            switch (result.Step)
            {
                case UpdateRestartStep.Going:
                    ShowToast(L10n.Get(way == UpdateRestartWay.Restart ? "RestartingForUpdates" : "ShuttingDownForUpdates"), NoticeKind.Working);
                    break;
                case UpdateRestartStep.AskAgain when here:
                    MenuAskUpdates(way);
                    break;
                case UpdateRestartStep.DidntClose:
                    string names = WindowsUpdateTexts.Names(result.Games);
                    // Said also when the menu is gone, and then nothing more happens.
                    ShowToast(L10n.Format("GameDidntClose0", names), NoticeKind.Error);
                    if (!here) break;
                    FillMenuBody();
                    AskInMenu(L10n.Format("GameDidntClose0", names), L10n.Format("GameDidntCloseDetail0", names), WindowsUpdateTexts.Anyway(way),
                        () => _ = MenuFinishUpdatesAsync(way, result.Games.Select(g => g.Key).ToList(), game, force: true), Palette.Danger);
                    break;
                default:
                    if (WindowsUpdateTexts.Stopped(result) is { } why) ShowToast(why, NoticeKind.Error);
                    break;
            }
        }
    }
}

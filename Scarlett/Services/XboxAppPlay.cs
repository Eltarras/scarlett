using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Scarlett.Services
{
    /// <summary>
    /// Presses Play on a game's page in the Xbox app. Some setups (seen on an Xbox Ally X with the newer Xbox app) don't
    /// start an Xbox game launched the Start-menu way: Xbox opens the game's page in the Xbox app instead, behind the
    /// loading screen. The page's own Play button does start it, so Scarlett presses it through UI Automation, the
    /// interface screen readers use. Only on the page of the game being launched, and only a Play button.
    /// </summary>
    internal static class XboxAppPlay
    {
        public enum Result { Pressed, NotThatGame, NoButton, Failed }

        /// <summary>
        /// Play in the languages the Xbox app may be in. The button is also recognised by its automation id, which doesn't
        /// change with the language; the label is the fallback.
        /// </summary>
        private static readonly HashSet<string> PlayLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            "Play", "Jugar", "Jogar", "Gioca", "Main", "Mainkan", "开始游戏", "玩", "玩游戏", "畅玩", "Jouer", "Spielen", "Spelen", "Graj", "Играть",
            "プレイ", "플레이", "Oyna", "Spela", "Spill", "Spil", "Pelaa", "Hrát",
        };

        /// <summary>Find the game's page in the Xbox app's window and press its Play button.</summary>
        /// <param name="detail">What was found, for the log (button names when none was pressed).</param>
        /// <param name="dryRun">Find the button but don't press it (a check against a real page).</param>
        public static Result TryPress(IntPtr xboxAppWindow, IReadOnlyList<string> gameNames, out string detail, bool dryRun = false)
        {
            detail = "";
            try
            {
                using var reading = UiaReading.Open(out detail);
                if (reading == null) return Result.Failed;
                int count = 0;
                var titles = new List<double[]>();
                var buttons = new List<(UiaElement Element, string Name, string Id, double[] Rect)>();
                var wanted = gameNames.Select(Simple).Where(n => n.Length >= 3).Distinct().ToList();
                foreach (var target in PageWindows(xboxAppWindow))
                {
                    var found = reading.Read(target);
                    count += found.Count;
                    foreach (var element in found)
                    {
                        if (element.Offscreen) continue;
                        // The game's title on its page (a text, "Brotato" above Play on Xbox app 2701's page).
                        if (element.Type is UiaReading.TextType or UiaReading.HeaderType && wanted.Contains(Simple(element.Name)) && element.Rect is { } title) titles.Add(title);
                        if (element.Type is not (UiaReading.ButtonType or UiaReading.SplitButtonType)) continue;
                        if (!element.Enabled || element.Rect is not { } rect) continue;
                        buttons.Add((element, element.Name, element.Id, rect));
                    }
                }
                if (count == 0) { detail = "the page shows nothing yet"; return Result.NoButton; }

                // A Play button: by automation id (any language), else by its label (Xbox app 2701 gives it no id).
                var plays = buttons.Where(b => IsPlayId(b.Id)).ToList();
                if (plays.Count == 0) plays = buttons.Where(b => PlayLabels.Contains(b.Name.Trim())).ToList();
                if (plays.Count == 0)
                {
                    detail = $"{count} elements, buttons: " + string.Join(", ", buttons.Take(24).Select(b => $"\"{b.Name}\"#{b.Id}"));
                    return Result.NoButton;
                }
                // The one that belongs to this game: the nearest below the game's title. Any other page (Home, with a Play
                // for another game and this one's name on a tile) has no such title over a Play.
                var play = plays.SelectMany(b => titles.Where(t => b.Rect[1] >= t[1] + t[3] - 1 && b.Rect[1] - t[1] < 8 * t[3] + 400
                                                                   && b.Rect[0] < t[0] + t[2] && t[0] < b.Rect[0] + b.Rect[2])
                                                         .Select(t => (Button: b, Gap: b.Rect[1] - t[1])))
                                .OrderBy(x => x.Gap).Select(x => x.Button).FirstOrDefault();
                if (play.Element == null)
                {
                    detail = $"Play found ({plays.Count}) but not under a title naming {string.Join(" / ", gameNames)} ({titles.Count} titles)";
                    return Result.NotThatGame;
                }

                if (dryRun) { detail = $"would press \"{play.Name}\"#{play.Id} at {play.Rect[0]:0},{play.Rect[1]:0} ({count} elements)"; return Result.Pressed; }
                var pressed = UiaReading.Press(play.Element);
                detail = pressed == null ? $"\"{play.Name}\"#{play.Id} can't be pressed" : $"\"{play.Name}\"#{play.Id}";
                return pressed == true ? Result.Pressed : Result.Failed;
            }
            catch (Exception ex)
            {
                detail = ex.Message;
                return Result.Failed;
            }
        }

        /// <summary>
        /// Where the page can be read. The Xbox app (2701, XboxPcAppCE) is a web page in WebView2: its own window shows no
        /// elements to UI Automation, the page is behind the render window inside it. Chromium builds that tree only once
        /// something asks, so the first read can come back empty; the caller tries again. The window itself comes last, for
        /// an Xbox app that draws its own controls.
        /// </summary>
        private static List<IntPtr> PageWindows(IntPtr window)
        {
            var found = new List<IntPtr>();
            EnumChildWindows(window, (child, _) =>
            {
                var name = new StringBuilder(64);
                GetClassName(child, name, name.Capacity);
                if (name.ToString() == "Chrome_RenderWidgetHostHWND" && IsWindowVisible(child)) found.Add(child);
                return true;
            }, IntPtr.Zero);
            found.Add(window);
            return found;
        }

        private static bool IsPlayId(string id) =>
            id.Length > 0 && id.Contains("play", StringComparison.OrdinalIgnoreCase)
            && !id.Contains("player", StringComparison.OrdinalIgnoreCase) && !id.Contains("playtime", StringComparison.OrdinalIgnoreCase)
            && !id.Contains("display", StringComparison.OrdinalIgnoreCase) && !id.Contains("playlist", StringComparison.OrdinalIgnoreCase);

        /// <summary>Letters and digits only, lower case: "Minecraft® for Windows" and "Minecraft for Windows" are the same.</summary>
        private static string Simple(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    }
}

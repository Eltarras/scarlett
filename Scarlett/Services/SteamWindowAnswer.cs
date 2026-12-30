using Microsoft.Win32;
using Scarlett.Services.Library;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Steam's question on the loading screen, with Steam's own options (<see cref="ExperimentalFeature.LoadingScreenAnswers"/>):
    /// reads it in Steam's window, and presses the button the player picked there, once and only if the same question is
    /// still up. <see cref="SteamAnswer"/> has the rules, this has the window. What is read is shown and never logged: it can
    /// name the player's other PCs.
    /// </summary>
    internal sealed class SteamWindowAnswer
    {
        private readonly SteamAnswer _answer = new();
        private readonly string _game;
        private AccessibleReading? _reading;

        public SteamWindowAnswer(string game) => _game = game;

        public FoundDialog? Dialog => _answer.Dialog;
        public int Picked => _answer.Picked;
        public bool Cancelled => _answer.Cancelled;

        /// <summary>One look while Steam's log says that it waits for the player.</summary>
        public SteamAnswerStep Look(int turn, SteamQuestion question, IntPtr window)
        {
            var asks = SteamDialog.For(question);
            var step = _answer.Look(turn, asks != null && window != IntPtr.Zero, DateTime.UtcNow, out bool read);
            if (read) _ = Task.Run(() => Read(turn, asks!, window));
            return step;
        }

        private async Task Read(int turn, SteamDialog asks, IntPtr window)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var until = DateTime.UtcNow + SteamAnswer.ReadsFor;
            int elements = 0;
            AccessibleReading? reading = null;
            FoundDialog? found = null;
            try
            {
                var texts = Texts();
                // More than once: the page needs a moment to wake, and the question may only just be coming up.
                while (texts != null && found == null && DateTime.UtcNow < until)
                {
                    // Each time: a page that is still being loaded, or drawn anew, starts asleep.
                    AccessibleReading.Wake(window);
                    reading?.Dispose();
                    reading = AccessibleReading.Of(window, until);
                    elements = reading.Elements.Count;
                    // Cut off, there could be a second place like it further on.
                    found = reading.CutOff ? null : asks.Find(reading.Elements, texts);
                    if (found != null && !await CanAnswer(reading, found)) found = null;
                    if (found == null) await Task.Delay(300);
                }
                if (texts == null) DebugLogger.Log($"[Launch] {_game}: Steam's texts weren't found, so its question is answered in Steam");
            }
            catch (Exception ex) { DebugLogger.Log($"[Launch] {_game}: Steam's question can't be read: {ex.Message}"); found = null; }
            _reading = reading;
            bool taken = _answer.Read(turn, found);
            if (!taken) reading?.Dispose();
            DebugLogger.Log($"[Launch] {_game}: Steam's question {(taken ? $"read, {found!.Options.Count} options" : "not read")}, {elements} elements in {clock.ElapsedMilliseconds} ms");
        }

        /// <summary>All options can be pressed, or none is shown. The page works that out once it is asked, within a tenth of a second.</summary>
        private static async Task<bool> CanAnswer(AccessibleReading reading, FoundDialog dialog)
        {
            for (int looks = 0; looks < 10; looks++)
            {
                if (dialog.Options.Count(o => reading.CanPress(o.At)) == dialog.Options.Count) return true;
                await Task.Delay(50);
            }
            return false;
        }

        /// <summary>The player picked an option: Steam's button is pressed, once. False when the question can't be answered (any more).</summary>
        public bool Pick(int turn, int option)
        {
            if (_reading is not { } reading || _answer.Dialog is not { } dialog || !_answer.Pick(turn, option, DateTime.UtcNow)) return false;
            DebugLogger.Log($"[Launch] {_game}: passing the player's answer on to Steam (option {option + 1} of {dialog.Options.Count})");
            _ = Task.Run(() => Press(turn, reading, dialog, option));
            return true;
        }

        private async Task Press(int turn, AccessibleReading reading, FoundDialog dialog, int option)
        {
            try
            {
                bool same = reading.StillThere(dialog.TitleAt) && dialog.Options.All(o => reading.StillThere(o.At));
                if (!same) DebugLogger.Log($"[Launch] {_game}: Steam's question has changed; nothing was pressed");
                else if (!reading.Press(dialog.Options[option].At)) DebugLogger.Log($"[Launch] {_game}: Steam's button didn't take the press");
                // Steam's log tells a start that goes on. Of one that is cancelled it can say nothing, but the question goes.
                for (int looks = 0; looks < 20; looks++)
                {
                    await Task.Delay(300);
                    if (reading.StillThere(dialog.Options[option].At)) continue;
                    if (same) _answer.Gone(turn);
                    DebugLogger.Log($"[Launch] {_game}: the question is gone from Steam's window");
                    break;
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Launch] {_game}: the answer can't be passed on: {ex.Message}"); }
            finally { reading.Dispose(); }
        }

        // ── Steam's own texts ───────────────────────────────────────────

        private static (string Key, SteamTexts? Texts)? _texts;

        /// <summary>Read when a question needs them, about 25 MB, and kept while Steam and its language stay the same.</summary>
        private static SteamTexts? Texts()
        {
            if (GameSources.SteamPath() is not { } steam) return null;
            var folder = new DirectoryInfo(Path.Combine(steam, "steamui"));
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("Language") is not string language || !folder.Exists) return null;
            var programs = folder.GetFiles("*.js").OrderByDescending(f => f.Length).Take(4).ToList();
            string now = string.Join('|', programs.Select(f => $"{f.Name} {f.Length} {f.LastWriteTimeUtc.Ticks}").Append(language));
            if (_texts is { } kept && kept.Key == now) return kept.Texts;
            SteamTexts? texts = null;
            foreach (var program in programs)
            {
                string code = File.ReadAllText(program.FullName);
                if (SteamTexts.FileOf(code, "steamui", language) is not { } own) continue;
                texts = new SteamTexts(new[] { own, SteamTexts.FileOf(code, "shared", language) }.OfType<string>()
                    .Select(name => Path.Combine(folder.FullName, name)).Where(File.Exists).Select(File.ReadAllText).ToList(), SteamDialog.Texts);
                break;
            }
            _texts = (now, texts);
            return texts;
        }
    }
}

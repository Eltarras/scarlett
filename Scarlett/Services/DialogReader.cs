using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Scarlett.Services
{
    /// <summary>A button in a relayed dialog.</summary>
    public sealed record PromptButton(string Label, IntPtr Hwnd);

    /// <summary>One visible control of a Windows dialog, as Windows names it.</summary>
    /// <param name="Style">Its window style (GWL_STYLE).</param>
    internal readonly record struct DialogControl(string Class, int Style, string Text, bool Enabled, IntPtr Hwnd);

    /// <summary>One element of a dialog that draws itself, as Windows' accessibility interface describes it.</summary>
    /// <param name="Type">Its UI Automation control type.</param>
    /// <param name="Help">For a command link: the note under it.</param>
    /// <param name="IsWindow">It is a control of its own, and so among the <see cref="DialogControl"/>s too.</param>
    /// <param name="Id">Its automation ID: not a text, so the same in every language.</param>
    internal readonly record struct DrawnElement(int Type, string Name, string Help, bool Offscreen, bool IsWindow, string Id = "");

    /// <summary>What a Windows dialog says and offers.</summary>
    /// <param name="Buttons">Its push buttons, as they are answered with. Empty with <paramref name="OnlyThere"/>.</param>
    /// <param name="OnlyThere">
    /// It can only be answered in its own window: it has something to tick, to fill in or to read through (an installer's
    /// license), or a button that can't be read. Its buttons alone would leave that out.
    /// </param>
    /// <param name="Drawn">A dialog of the newer kind: its text is drawn, so it isn't among the controls.</param>
    internal sealed record DialogContent(string Text, IReadOnlyList<PromptButton> Buttons, bool OnlyThere, bool Drawn);

    /// <summary>
    /// Tells from a Windows dialog's controls whether the loading screen can ask its question: all of what it offers, or
    /// nothing. No WinUI and no window calls here.
    /// </summary>
    internal static class DialogReader
    {
        // The kinds of button (BS_TYPEMASK).
        private const int Push = 0x0, DefaultPush = 0x1, GroupBox = 0x7, CommandLink = 0xE, DefaultCommandLink = 0xF;

        /// <summary>Controls that hold something to fill in, pick, or read through.</summary>
        private static readonly string[] ToFillIn = { "Edit", "RichEdit", "ComboBox", "ListBox", "SysListView32", "SysTreeView32", "SysDateTimePick32", "SysIPAddress32",
            "msctls_hotkey32", "msctls_trackbar32", "Internet Explorer_Server", "Chrome_RenderWidgetHostHWND" };

        public static DialogContent Read(IEnumerable<DialogControl> controls)
        {
            var text = new List<string>();
            var buttons = new List<PromptButton>();
            bool onlyThere = false, drawn = false;
            foreach (var c in controls)
            {
                string label = c.Text.Trim();
                if (c.Class.Equals("Button", StringComparison.OrdinalIgnoreCase))
                {
                    int kind = c.Style & 0xF;
                    if (kind == GroupBox) continue;
                    if (kind is not (Push or DefaultPush or CommandLink or DefaultCommandLink)) { onlyThere = true; continue; }
                    if (!c.Enabled) continue; // it can't be chosen there either
                    label = label.Replace("&", "");
                    if (label.Length == 0) onlyThere = true;
                    else buttons.Add(new PromptButton(label, c.Hwnd));
                }
                else if (c.Class.Equals("DirectUIHWND", StringComparison.OrdinalIgnoreCase)) drawn = true;
                else if (ToFillIn.Any(name => c.Class.StartsWith(name, StringComparison.OrdinalIgnoreCase))) onlyThere = true;
                else if (label.Length > 0 && c.Class.Equals("Static", StringComparison.OrdinalIgnoreCase)) text.Add(label.Replace("&", ""));
                else if (label.Length > 0 && c.Class.Equals("SysLink", StringComparison.OrdinalIgnoreCase)) text.Add(Regex.Replace(label, "<[^>]*>", ""));
            }
            return new DialogContent(string.Join('\n', text), onlyThere ? Array.Empty<PromptButton>() : buttons, onlyThere, drawn);
        }

        // UI Automation control types (UIAutomationClient.h) that hold something to press, tick, fill in or pick.
        private const int DrawnText = 50020;
        private static readonly int[] DrawnToFillIn = { 50000 /* button */, 50002 /* check box */, 50003 /* combo box */, 50004 /* edit */, 50008 /* list */,
            50013 /* radio button */, 50015 /* slider */, 50023 /* tree */, 50031 /* split button */ };

        /// <summary>The buttons of a window's title bar.</summary>
        private static readonly string[] TitleBar = { "Close", "Minimize", "Maximize", "Restore", "Minimize-Restore", "Maximize-Restore" };

        /// <summary>Something to press, tick or fill in that is drawn: not among the dialog's controls, so it can't be offered.</summary>
        public static bool NeedsItsWindow(DrawnElement e) =>
            !e.IsWindow && !e.Offscreen && DrawnToFillIn.Contains(e.Type) && !(e.Type == 50000 && TitleBar.Contains(e.Id));

        /// <summary>
        /// The same for a dialog that draws its text (<see cref="DialogContent.Drawn"/>), with what it draws: the text, the
        /// notes under its command links (on a line of their own in the button's label), and whether it drew something that
        /// isn't a control of its own, as its tick box or "See details".
        /// </summary>
        public static DialogContent WithDrawn(DialogContent dialog, IReadOnlyCollection<DrawnElement> elements)
        {
            string text = string.Join('\n', elements.Where(e => e.Type == DrawnText && !e.Offscreen && e.Name.Trim().Length > 0).Select(e => e.Name.Trim()));
            if (text.Length == 0 || elements.Any(NeedsItsWindow))
                return dialog with { Text = text, Buttons = Array.Empty<PromptButton>(), OnlyThere = true };
            var buttons = dialog.Buttons.Select(b => elements.FirstOrDefault(e => e.IsWindow && e.Help.Trim().Length > 0 && e.Name.Replace("&", "").Trim() == b.Label) is { Help: { } note }
                ? b with { Label = b.Label + "\n" + note.Trim() } : b);
            return dialog with { Text = text, Buttons = buttons.ToList() };
        }
    }
}

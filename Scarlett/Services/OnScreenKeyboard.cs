using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.UI.ViewManagement;

namespace Scarlett.Services
{
    /// <summary>
    /// The touch keyboard. In a desktop app InputPane has to be fetched for Scarlett's window (GetForCurrentView has no
    /// view to use); if that's refused, the keyboard's own toggle opens it.
    /// </summary>
    internal static class OnScreenKeyboard
    {
        private static InputPane? Pane()
        {
            try { return App.MainHwnd != IntPtr.Zero ? InputPaneInterop.GetForWindow(App.MainHwnd) : null; }
            catch (Exception ex) { DebugLogger.Log($"[Keyboard] no input pane: {ex.Message}"); return null; }
        }

        public static void Show()
        {
            var pane = Pane();
            try { if (pane != null && (pane.Visible || pane.TryShow())) return; }
            catch (Exception ex) { DebugLogger.Log($"[Keyboard] show failed: {ex.Message}"); }
            if (pane?.Visible != true) Toggle();
        }

        public static void Hide()
        {
            try { Pane()?.TryHide(); }
            catch (Exception ex) { DebugLogger.Log($"[Keyboard] hide failed: {ex.Message}"); }
        }

        /// <summary>Opens the keyboard if it's closed, closes it if it's open (Command Center's keyboard button).</summary>
        public static void Toggle()
        {
            try
            {
                var type = Type.GetTypeFromCLSID(new Guid("4ce576fa-83dc-4F88-951c-9d0782b4e376"));
                if (type != null && Activator.CreateInstance(type) is ITipInvocation tip) { tip.Toggle(GetDesktopWindow()); return; }
            }
            catch { }
            try { Process.Start(new ProcessStartInfo(@"C:\Program Files\Common Files\microsoft shared\ink\TabTip.exe") { UseShellExecute = true }); }
            catch (Exception ex) { DebugLogger.Log($"[Keyboard] toggle failed: {ex.Message}"); }
        }

        [ComImport, Guid("37c994e7-432b-4834-a2f7-dce1f13b834b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITipInvocation { void Toggle(IntPtr hwnd); }

        [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    }
}

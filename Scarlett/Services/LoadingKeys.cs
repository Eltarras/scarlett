using Scarlett.Models;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    /// <summary>
    /// The loading screen's keys while another program has the keyboard: its window never takes the focus, so Windows sends
    /// it no keys. Held as hotkeys of the main window's for that long. UI thread only.
    /// </summary>
    internal sealed class LoadingKeys : IDisposable
    {
        private const int FirstId = 0x6B00;
        private readonly IntPtr _window;
        private readonly Action<PadButton> _press;
        private readonly SubclassProc _proc;
        private readonly UIntPtr _subclassId = new(0x4C4Bu);
        private readonly List<(int Id, LoadingKey Key)> _held = new();
        private IReadOnlyList<LoadingKey> _wanted = Array.Empty<LoadingKey>();
        private bool _listens;

        public LoadingKeys(IntPtr window, Action<PadButton> press)
        {
            _window = window;
            _press = press;
            _proc = Dispatch;
        }

        /// <summary>These keys and no others are the loading screen's from now on.</summary>
        public void Hold(IReadOnlyList<LoadingKey> keys)
        {
            if (keys.SequenceEqual(_wanted)) return;
            _wanted = keys;
            foreach (var (id, _) in _held) UnregisterHotKey(_window, id);
            _held.Clear();
            if (keys.Count > 0 && !_listens) _listens = SetWindowSubclass(_window, _proc, _subclassId, UIntPtr.Zero);
            if (!_listens) return;
            foreach (var key in keys)
            {
                int id = FirstId + (int)key.Key;
                if (RegisterHotKey(_window, id, 0x4000 /* MOD_NOREPEAT */, key.Key)) _held.Add((id, key));
                else DebugLogger.Log($"[Launch] another program has the key {key.Key:X} already");
            }
            if (keys.Count > 0) return;
            RemoveWindowSubclass(_window, _proc, _subclassId);
            _listens = false;
        }

        public void Dispose() => Hold(Array.Empty<LoadingKey>());

        private IntPtr Dispatch(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
        {
            if (message == 0x0312 /* WM_HOTKEY */)
                foreach (var (held, key) in _held)
                    if (held == wParam.ToInt32())
                    {
                        InputHints.Key();
                        // An exception out of a window procedure would end Scarlett.
                        try { _press(key.Button); }
                        catch (Exception ex) { DebugLogger.Log($"[Launch] {key.Button} from the keyboard failed: {ex}"); }
                        return IntPtr.Zero;
                    }
            return DefSubclassProc(hwnd, message, wParam, lParam);
        }

        private delegate IntPtr SubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);
        [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id, UIntPtr data);
        [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id);
        [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    }
}

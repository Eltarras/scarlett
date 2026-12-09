using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Scarlett.Services
{
    /// <summary>
    /// A controller's Xbox button through GameInput, the input layer Windows itself reads controllers with. On the ROG
    /// Xbox Allys the button reaches nothing else an app can read: not XInput's unnamed state call, not ASUS's button
    /// reports, not a key. GameInput reports it to a callback, in front or not, and lets the app in front ask for the
    /// button for itself (<see cref="SetExclusive"/>), so Windows does not act on the same press.
    /// </summary>
    /// <remarks>
    /// GameInput.dll ships with Windows 11. This is its first interface (GameInput.h in the Windows SDK, IGameInput,
    /// 11BE2A7E-4254-445A-9C09-FFC40F006918), called through its method table: the numbers below are the methods'
    /// places in that table. Nothing here runs unless <see cref="Start"/> is called.
    /// </remarks>
    internal static unsafe class GameInputGuide
    {
        private const int Guide = 0x1;                             // GameInputSystemButtonGuide
        private const int DefaultPolicy = 0x0;                     // GameInputDefaultFocusPolicy
        private const int ExclusiveForegroundGuideButton = 0x8;    // GameInputExclusiveForegroundGuideButton
        private const int RegisterSystemButtonCallbackSlot = 10, UnregisterCallbackSlot = 13, SetFocusPolicySlot = 21;
        private static readonly Guid GameInputId = new("11BE2A7E-4254-445A-9C09-FFC40F006918");

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void SystemButtonCallback(ulong token, IntPtr context, IntPtr device, ulong timestamp, int current, int previous);

        private static readonly object Gate = new();
        private static IntPtr _gameInput;                  // IGameInput*, kept for the life of the app once made
        private static SystemButtonCallback? _callback;    // kept alive for as long as GameInput may call it
        private static ulong _token;
        private static bool _unavailable, _exclusive;
        private static int _down, _pressed;                // written on GameInput's thread

        /// <summary>The button is listened to.</summary>
        public static bool Listening { get { lock (Gate) return _token != 0; } }

        /// <summary>
        /// The button is down, or was pressed and let go since this was last read: a tap shorter than the time between
        /// two reads still counts as one press.
        /// </summary>
        public static bool ReadDown() => Interlocked.Exchange(ref _pressed, 0) != 0 | Volatile.Read(ref _down) != 0;

        /// <summary>Start listening to the Xbox button. False when GameInput isn't there or refuses; said once in the log.</summary>
        public static bool Start()
        {
            lock (Gate)
            {
                if (_token != 0) return true;
                if (_unavailable) return false;
                try
                {
                    if (_gameInput == IntPtr.Zero)
                    {
                        int created = GameInputCreate(out var made);
                        if (created < 0 || made == IntPtr.Zero) return Unavailable($"GameInputCreate 0x{created:X8}");
                        // The interface this file's method numbers belong to, asked for by name: a later GameInput may
                        // hand out a newer one first.
                        var id = GameInputId;
                        int asked = Marshal.QueryInterface(made, in id, out var first);
                        Marshal.Release(made);
                        if (asked < 0 || first == IntPtr.Zero) return Unavailable($"no first GameInput interface (0x{asked:X8})");
                        _gameInput = first;
                    }
                    _callback ??= OnSystemButton;
                    var register = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, IntPtr, IntPtr, ulong*, int>)Method(RegisterSystemButtonCallbackSlot);
                    ulong token = 0;
                    int registered = register(_gameInput, IntPtr.Zero, Guide, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(_callback), &token);
                    if (registered < 0 || token == 0) return Unavailable($"RegisterSystemButtonCallback 0x{registered:X8}");
                    _token = token;
                    DebugLogger.Log("[Input] Xbox button: listening through GameInput");
                    return true;
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                {
                    return Unavailable(ex.Message);
                }
            }
        }

        /// <summary>Stop listening, and give the button back to Windows if Scarlett had asked for it.</summary>
        public static void Stop()
        {
            lock (Gate)
            {
                if (_gameInput == IntPtr.Zero) return;
                ApplyExclusive(false);
                if (_token != 0)
                {
                    var unregister = (delegate* unmanaged[Stdcall]<IntPtr, ulong, ulong, byte>)Method(UnregisterCallbackSlot);
                    unregister(_gameInput, _token, 500_000 /* microseconds to wait for a callback that is running */);
                    _token = 0;
                }
                Volatile.Write(ref _down, 0);
                Interlocked.Exchange(ref _pressed, 0);
            }
        }

        /// <summary>
        /// While Scarlett's window is in front, have the Xbox button for Scarlett alone (GameInput's focus policy), so
        /// Windows doesn't open its own screen on the press Scarlett acts on. Has no say while another app is in front.
        /// </summary>
        public static void SetExclusive(bool exclusive)
        {
            lock (Gate)
            {
                if (_gameInput == IntPtr.Zero || _token == 0) return;
                ApplyExclusive(exclusive);
            }
        }

        private static void ApplyExclusive(bool exclusive)
        {
            if (exclusive == _exclusive) return;
            var setPolicy = (delegate* unmanaged[Stdcall]<IntPtr, int, void>)Method(SetFocusPolicySlot);
            setPolicy(_gameInput, exclusive ? ExclusiveForegroundGuideButton : DefaultPolicy);
            _exclusive = exclusive;
            DebugLogger.Log($"[Input] Xbox button: {(exclusive ? "asked for it alone while Scarlett is in front" : "shared with Windows again")} (GameInput)");
        }

        private static IntPtr Method(int slot) => (*(IntPtr**)_gameInput)[slot];

        private static bool Unavailable(string why)
        {
            _unavailable = true;
            DebugLogger.Log($"[Input] Xbox button: GameInput can't be used: {why}");
            return false;
        }

        // On a thread of GameInput's: only the two flags are touched.
        private static void OnSystemButton(ulong token, IntPtr context, IntPtr device, ulong timestamp, int current, int previous)
        {
            bool down = (current & Guide) != 0;
            if (down) Interlocked.Exchange(ref _pressed, 1);
            Volatile.Write(ref _down, down ? 1 : 0);
        }

        [DllImport("GameInput.dll", ExactSpelling = true)]
        private static extern int GameInputCreate(out IntPtr gameInput);
    }
}

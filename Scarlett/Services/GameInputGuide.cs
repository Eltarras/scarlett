using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Scarlett.Services
{
    /// <summary>
    /// A controller's Xbox button through GameInput, the input layer Windows itself reads controllers with. On the ROG
    /// Xbox Allys the button reaches nothing else an app can read: not XInput's unnamed state call, not ASUS's button
    /// reports, not a key. GameInput reports it, and lets an app claim it (<see cref="Claim"/>), so Windows does not
    /// act on the same press.
    /// </summary>
    /// <remarks>
    /// Two GameInputs exist. The one installed with the Xbox app and on the Xbox Allys (GameInputRedist.dll, API 4,
    /// GameInput.h in Microsoft's GameInput repository) gives system buttons as readings and claims them with
    /// background input. The one in Windows itself (GameInput.dll, API 0, GameInput.h in the Windows SDK) has a
    /// system button callback and a focus policy. The newer one is used where it is installed. Both are called through
    /// their method tables: the numbers below are the methods' places in them. Nothing here runs unless
    /// <see cref="Start"/> is called.
    /// </remarks>
    internal static unsafe class GameInputGuide
    {
        private const int Guide = 0x1;                             // GameInputSystemButtonGuide

        // API 4 (IGameInput F2DAAE4C-…, IGameInputReading, IGameInputDevice)
        private static readonly Guid RedistId = new("F2DAAE4C-4D21-4250-8953-4F791E6279AB");
        private const int KindGamepad = 0x00040000, KindSystemButton = 0x00200000;
        private const int RedistGetCurrentReading = 4, RedistRegisterReadingCallback = 7, RedistRegisterDeviceCallback = 8, RedistUnregisterCallback = 9, RedistEnableBackgroundInput = 13;
        private const int ReadingGetDevice = 5, ReadingGetSystemButtonState = 21;
        private const int DeviceGetVendorId = 3, DeviceGetProductId = 4, DeviceGetSupportedSystemButtons = 14;

        // API 0 (IGameInput 11BE2A7E-…)
        private static readonly Guid InboxId = new("11BE2A7E-4254-445A-9C09-FFC40F006918");
        private const int InboxRegisterSystemButtonCallback = 10, InboxUnregisterCallback = 13, InboxSetFocusPolicy = 21;
        private const int ExclusiveForegroundGuideButton = 0x8;    // GameInputExclusiveForegroundGuideButton

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void ReadingCallback(ulong token, IntPtr context, IntPtr reading);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void DeviceCallback(ulong token, IntPtr context, int deviceEvent, IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void SystemButtonCallback(ulong token, IntPtr context, IntPtr device, ulong timestamp, int current, int previous);

        private static readonly object Gate = new();
        private static IntPtr _gameInput;                  // IGameInput*, kept for the life of the app once made
        private static bool _redist;                       // which of the two _gameInput is
        private static ReadingCallback? _onReading;        // kept alive for as long as GameInput may call them
        private static SystemButtonCallback? _onSystemButton;
        private static DeviceCallback? _onDevice;
        private static ulong _token, _deviceToken;
        private static bool _unavailable, _claimed;
        private static int _down, _pressed, _readings;     // written on GameInput's thread

        /// <summary>The button is listened to.</summary>
        public static bool Listening { get { lock (Gate) return _token != 0; } }

        /// <summary>How many times GameInput has called back: tells whether it calls for the button alone or for every report.</summary>
        public static int Readings => Volatile.Read(ref _readings);

        /// <summary>
        /// The button is down, or was pressed and let go since this was last read: a tap shorter than the time between
        /// two reads still counts as one press.
        /// </summary>
        public static bool ReadDown()
        {
            bool told = Interlocked.Exchange(ref _pressed, 0) != 0 | Volatile.Read(ref _down) != 0;
            // Asked as well as told: the installed GameInput's current reading says whether the button is down now.
            bool asked = AskDown();
            if (asked && !told && Interlocked.Exchange(ref _askedOnly, 1) == 0)
                DebugLogger.Log("[Input] Xbox button: GameInput shows it down when asked, without having called");
            return told | asked;
        }

        private static int _askedOnly;

        private static bool AskDown()
        {
            if (!_redist || _gameInput == IntPtr.Zero || Volatile.Read(ref _listening) == 0) return false;
            IntPtr reading = IntPtr.Zero;
            var current = (delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr*, int>)Method(RedistGetCurrentReading);
            if (current(_gameInput, KindSystemButton, IntPtr.Zero, &reading) < 0 || reading == IntPtr.Zero) return false;
            try
            {
                int buttons = 0;
                var state = (delegate* unmanaged[Stdcall]<IntPtr, int*, byte>)Method(reading, ReadingGetSystemButtonState);
                return state(reading, &buttons) != 0 && (buttons & Guide) != 0;
            }
            finally { Marshal.Release(reading); }
        }

        private static int _listening; // _token != 0, readable without the lock

        /// <summary>Start listening to the Xbox button. False when GameInput isn't there or refuses; said once in the log.</summary>
        public static bool Start()
        {
            lock (Gate)
            {
                if (_token != 0) return true;
                if (_unavailable) return false;
                if (_gameInput == IntPtr.Zero && !Create()) return false;
                ulong token = 0;
                int registered;
                if (_redist)
                {
                    _onReading ??= OnReading;
                    var register = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, IntPtr, IntPtr, ulong*, int>)Method(RedistRegisterReadingCallback);
                    registered = register(_gameInput, IntPtr.Zero, KindSystemButton, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(_onReading), &token);
                }
                else
                {
                    _onSystemButton ??= OnSystemButton;
                    var register = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, IntPtr, IntPtr, ulong*, int>)Method(InboxRegisterSystemButtonCallback);
                    registered = register(_gameInput, IntPtr.Zero, Guide, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(_onSystemButton), &token);
                }
                if (registered < 0 || token == 0) return Unavailable($"registering for the button failed (0x{registered:X8})");
                _token = token;
                Volatile.Write(ref _listening, 1);
                DebugLogger.Log($"[Input] Xbox button: listening through GameInput ({(_redist ? "installed, API 4" : "Windows' own, API 0")})");
                if (_redist)
                {
                    // Which controllers GameInput shows this app, and when: said in the log as they come and go.
                    _onDevice ??= OnDevice;
                    var devices = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, IntPtr, IntPtr, ulong*, int>)Method(RedistRegisterDeviceCallback);
                    ulong deviceToken = 0;
                    int watched = devices(_gameInput, IntPtr.Zero, KindGamepad | KindSystemButton, IntPtr.Zero, Marshal.GetFunctionPointerForDelegate(_onDevice), &deviceToken);
                    _deviceToken = watched >= 0 ? deviceToken : 0;
                    if (watched < 0) DebugLogger.Log($"[Input] Xbox button: GameInput won't tell about controllers (0x{watched:X8})");
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        foreach (int wait in new[] { 1500, 6500 })
                        {
                            Thread.Sleep(wait);
                            DebugLogger.Log($"[Input] Xbox button: GameInput sees {Describe()}; calls so far: {Readings}");
                        }
                    });
                }
                return true;
            }
        }

        // The installed GameInput where there is one, else Windows' own.
        private static bool Create()
        {
            string why;
            try
            {
                var id = RedistId;
                int made = GameInputInitialize(in id, out var redist);
                if (made >= 0 && redist != IntPtr.Zero)
                {
                    _gameInput = redist;
                    _redist = true;
                    return true;
                }
                why = $"installed GameInput 0x{made:X8}";
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                why = "no installed GameInput";
            }
            try
            {
                int created = GameInputCreate(out var made);
                if (created < 0 || made == IntPtr.Zero) return Unavailable($"{why}; Windows' own 0x{created:X8}");
                // The interface the method numbers belong to, asked for by name: the library may hand out a newer one first.
                var id = InboxId;
                int asked = Marshal.QueryInterface(made, in id, out var first);
                Marshal.Release(made);
                if (asked < 0 || first == IntPtr.Zero) return Unavailable($"{why}; Windows' own has no first interface (0x{asked:X8})");
                _gameInput = first;
                _redist = false;
                return true;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return Unavailable($"{why}; {ex.Message}");
            }
        }

        /// <summary>Stop listening, and give the button back to Windows if Scarlett had claimed it.</summary>
        public static void Stop()
        {
            lock (Gate)
            {
                if (_gameInput == IntPtr.Zero) return;
                ApplyClaim(false);
                Volatile.Write(ref _listening, 0);
                if (_token != 0)
                {
                    if (_redist)
                    {
                        var unregister = (delegate* unmanaged[Stdcall]<IntPtr, ulong, byte>)Method(RedistUnregisterCallback);
                        unregister(_gameInput, _token);
                        if (_deviceToken != 0) unregister(_gameInput, _deviceToken);
                        _deviceToken = 0;
                    }
                    else
                    {
                        var unregister = (delegate* unmanaged[Stdcall]<IntPtr, ulong, ulong, byte>)Method(InboxUnregisterCallback);
                        unregister(_gameInput, _token, 500_000 /* microseconds to wait for a callback that is running */);
                    }
                    _token = 0;
                }
                Volatile.Write(ref _down, 0);
                Interlocked.Exchange(ref _pressed, 0);
            }
        }

        /// <summary>
        /// Claim the Xbox button for Scarlett, so Windows doesn't open its own screen on the press Scarlett acts on, or
        /// give it back. With the installed GameInput the claim is background input, which holds whatever is in front;
        /// with Windows' own it is a focus policy, which holds only while Scarlett's window is in front.
        /// </summary>
        public static void Claim(bool claim)
        {
            lock (Gate)
            {
                if (_gameInput == IntPtr.Zero || _token == 0) return;
                ApplyClaim(claim);
            }
        }

        private static void ApplyClaim(bool claim)
        {
            if (claim == _claimed) return;
            if (_redist)
            {
                var background = (delegate* unmanaged[Stdcall]<IntPtr, byte, void>)Method(RedistEnableBackgroundInput);
                background(_gameInput, (byte)(claim ? 1 : 0));
            }
            else
            {
                var setPolicy = (delegate* unmanaged[Stdcall]<IntPtr, int, void>)Method(InboxSetFocusPolicy);
                setPolicy(_gameInput, claim ? ExclusiveForegroundGuideButton : 0);
            }
            _claimed = claim;
            DebugLogger.Log($"[Input] Xbox button: {(claim ? "claimed for Scarlett" : "given back to Windows")} (GameInput)");
        }

        /// <summary>The controller the installed GameInput reads and the system buttons it says it has, for the log.</summary>
        internal static string Describe()
        {
            if (_gameInput == IntPtr.Zero || !_redist) return "nothing (not the installed GameInput)";
            IntPtr reading = IntPtr.Zero, device = IntPtr.Zero;
            try
            {
                var current = (delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr*, int>)Method(RedistGetCurrentReading);
                int got = current(_gameInput, KindGamepad, IntPtr.Zero, &reading);
                if (got < 0 || reading == IntPtr.Zero) return $"no gamepad reading yet (0x{got:X8})";
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)Method(reading, ReadingGetDevice))(reading, &device);
                if (device == IntPtr.Zero) return "a gamepad reading without a device";
                ushort vendor = ((delegate* unmanaged[Stdcall]<IntPtr, ushort>)Method(device, DeviceGetVendorId))(device);
                ushort product = ((delegate* unmanaged[Stdcall]<IntPtr, ushort>)Method(device, DeviceGetProductId))(device);
                int buttons = ((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(device, DeviceGetSupportedSystemButtons))(device);
                return $"gamepad {vendor:X4}:{product:X4}, system buttons 0x{buttons:X}";
            }
            finally
            {
                if (device != IntPtr.Zero) Marshal.Release(device);
                if (reading != IntPtr.Zero) Marshal.Release(reading);
            }
        }

        private static IntPtr Method(int slot) => Method(_gameInput, slot);
        private static IntPtr Method(IntPtr instance, int slot) => (*(IntPtr**)instance)[slot];

        private static bool Unavailable(string why)
        {
            _unavailable = true;
            DebugLogger.Log($"[Input] Xbox button: GameInput can't be used: {why}");
            return false;
        }

        // Both on a thread of GameInput's: only the flags are touched. The reading is GameInput's, not kept.
        private static void OnReading(ulong token, IntPtr context, IntPtr reading)
        {
            Interlocked.Increment(ref _readings);
            if (reading == IntPtr.Zero) return;
            int buttons = 0;
            var state = (delegate* unmanaged[Stdcall]<IntPtr, int*, byte>)Method(reading, ReadingGetSystemButtonState);
            if (state(reading, &buttons) == 0) return;
            Note((buttons & Guide) != 0);
        }

        private static void OnDevice(ulong token, IntPtr context, int deviceEvent, IntPtr device)
        {
            if (device == IntPtr.Zero || deviceEvent > 1) return; // 0 connected, 1 disconnected
            ushort vendor = ((delegate* unmanaged[Stdcall]<IntPtr, ushort>)Method(device, DeviceGetVendorId))(device);
            ushort product = ((delegate* unmanaged[Stdcall]<IntPtr, ushort>)Method(device, DeviceGetProductId))(device);
            int buttons = ((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(device, DeviceGetSupportedSystemButtons))(device);
            DebugLogger.Log($"[Input] Xbox button: GameInput controller {vendor:X4}:{product:X4} {(deviceEvent == 0 ? "connected" : "disconnected")} (system buttons 0x{buttons:X})");
        }

        private static void OnSystemButton(ulong token, IntPtr context, IntPtr device, ulong timestamp, int current, int previous)
        {
            Interlocked.Increment(ref _readings);
            Note((current & Guide) != 0);
        }

        private static void Note(bool down)
        {
            if (down) Interlocked.Exchange(ref _pressed, 1);
            Volatile.Write(ref _down, down ? 1 : 0);
        }

        [DllImport("GameInputRedist.dll", ExactSpelling = true)]
        private static extern int GameInputInitialize(in Guid riid, out IntPtr gameInput);

        [DllImport("GameInput.dll", ExactSpelling = true)]
        private static extern int GameInputCreate(out IntPtr gameInput);
    }
}

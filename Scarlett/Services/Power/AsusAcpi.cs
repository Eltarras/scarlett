using System;
using System.Runtime.InteropServices;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// Talks to ASUS's ATKACPI driver: the same channel Armoury Crate, G-Helper and Handheld Companion use
    /// to set power limits. Works from a normal (non-admin) process on the ROG Ally X.
    /// </summary>
    internal static class AsusAcpi
    {
        private const uint ControlCode = 0x0022240C;
        private const uint DSTS = 0x53545344; // read
        private const uint DEVS = 0x53564544; // write

        // AMD power limits (watts). Reads return only the "present" flag; values are write-only.
        public const uint SustainedLimit = 0x001200A3; // SPL
        public const uint SlowBoostLimit = 0x001200A0; // sPPT
        public const uint FastBoostLimit = 0x001200C1; // fPPT
        public const uint PerformanceMode = 0x00120075;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sa, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inBuf, uint inLen, byte[] outBuf, uint outLen, out uint returned, IntPtr overlapped);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);

        private static readonly object Lock = new();
        private static IntPtr _handle = IntPtr.Zero;
        private static long _retryAt;
        private static int _openError;

        // Sensors are read every second and the limits written again every few seconds: what is the same as before stays out
        // of the log. A limit's line comes again after a minute without a write (a sleep, a game closed).
        private static readonly LogOnce FailedReads = new();
        private static readonly LogOnce Limits = new(againAfterMs: 60_000);

        public static bool Available => Open() != IntPtr.Zero && IsPresent(SustainedLimit);

        private static IntPtr Open()
        {
            lock (Lock)
            {
                if (_handle != IntPtr.Zero) return _handle;
                // Other makers' PCs don't have the device, and sensors are read every second: ask again only now
                // and then, and say so once.
                if (Environment.TickCount64 < _retryAt) return IntPtr.Zero;
                var h = CreateFile(@"\\.\ATKACPI", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
                if (h == new IntPtr(-1))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error != _openError) DebugLogger.Log($"[ACPI] open failed: {error}");
                    _openError = error;
                    _retryAt = Environment.TickCount64 + 10_000;
                    return IntPtr.Zero;
                }
                _openError = 0;
                _handle = h;
                return h;
            }
        }

        private static int? Call(uint method, byte[] args) =>
            Ioctl(method, args, 16) is { } output ? BitConverter.ToInt32(output, 0) : null;

        /// <summary>One call to the driver: the answer as it came, <paramref name="outputLength"/> bytes, or null when the call failed.</summary>
        private static byte[]? Ioctl(uint method, byte[] args, int outputLength)
        {
            var h = Open();
            if (h == IntPtr.Zero) return null;
            var buf = new byte[8 + args.Length];
            BitConverter.GetBytes(method).CopyTo(buf, 0);
            BitConverter.GetBytes((uint)args.Length).CopyTo(buf, 4);
            args.CopyTo(buf, 8);
            var output = new byte[outputLength];
            int? error = null;
            lock (Lock)
            {
                if (!DeviceIoControl(h, ControlCode, buf, (uint)buf.Length, output, (uint)output.Length, out _, IntPtr.Zero))
                    error = Marshal.GetLastWin32Error();
            }
            LogCall(method, args, error);
            return error == null ? output : null;
        }

        /// <summary>
        /// Whether a call went through, for the log (<paramref name="error"/>: null, it did). A read that fails is said once,
        /// with what it asked for, and again when its error changes or it answers; a write that fails, every time.
        /// </summary>
        internal static void LogCall(uint method, byte[] args, int? error)
        {
            uint device = BitConverter.ToUInt32(args, 0);
            if (method != DSTS)
            {
                if (error != null) DebugLogger.Log($"[ACPI] writing 0x{device:X8} failed: error {error}");
                return;
            }
            string asked = Convert.ToHexString(args); // a fan's curve is read for one mode at a time
            if (error is int e)
            {
                if (FailedReads.IsNews(asked, $"{e}", Environment.TickCount64, out _))
                    DebugLogger.Log($"[ACPI] reading 0x{device:X8} failed: error {e} (said once)");
            }
            else if (FailedReads.IsOver(asked, out int repeats))
                DebugLogger.Log($"[ACPI] reading 0x{device:X8} works again after {repeats + 1} failed");
        }

        /// <summary>
        /// A write and the firmware's answer, for the log. The three power limits are written again every few seconds to hold
        /// them: only the first and every change get a line. One the firmware didn't accept always does, and so does every
        /// other setting.
        /// </summary>
        internal static void LogWrite(uint device, int value, int? answer, long now)
        {
            string line = $"{value} → {answer?.ToString() ?? "no answer"}", before = "";
            if (device is SustainedLimit or SlowBoostLimit or FastBoostLimit)
            {
                bool news = Limits.IsNews($"{device:X8}", line, now, out int repeats);
                if (!news && answer == 1) return;
                if (news && repeats > 0) before = $" (the one before was written {repeats} more times)";
            }
            DebugLogger.Log($"[ACPI] set 0x{device:X8} = {line}{before}");
        }

        public static int? Get(uint device) => Call(DSTS, BitConverter.GetBytes(device));

        /// <summary>
        /// Read a setting whose answer is longer than one number (the video memory sizes a newer Ally's firmware lists):
        /// the device id followed by <paramref name="zeroBytes"/> zero bytes, answered in <paramref name="answerLength"/>
        /// bytes. Null when the call itself failed.
        /// </summary>
        public static byte[]? GetLong(uint device, int zeroBytes, int answerLength)
        {
            var args = new byte[4 + zeroBytes];
            BitConverter.GetBytes(device).CopyTo(args, 0);
            return Ioctl(DSTS, args, answerLength);
        }

        /// <summary>
        /// A fan's own curve in one of the firmware's modes, as it answers (<see cref="FanCurve.Read"/>), or null when the
        /// call failed. Asked as the Linux asus-wmi driver does: the fan's id followed by the mode, with room for the 32 bytes
        /// some models answer with.
        /// </summary>
        public static byte[]? ReadFanCurve(uint fan, int mode)
        {
            var args = new byte[8];
            BitConverter.GetBytes(fan).CopyTo(args, 0);
            BitConverter.GetBytes(mode).CopyTo(args, 4);
            return Ioctl(DSTS, args, 32);
        }

        /// <summary>Write a fan's curve and return the firmware's answer (1 = accepted), or null when it wasn't sent or the call failed.</summary>
        public static int? WriteFanCurve(uint fan, byte[] curve)
        {
            if (!FanCurve.MayWrite(fan, curve))
            {
                DebugLogger.Log($"[ACPI] fan curve 0x{fan:X8} = {Convert.ToHexString(curve)} refused: not a curve Scarlett writes");
                return null;
            }
            return WriteCurve(fan, curve);
        }

        /// <summary>
        /// Write a fan's own curve in one of the modes back to it, unchanged (<see cref="FanCurve.OwnBytes"/>). Returns the firmware's
        /// answer (1 = accepted), or null when it couldn't be read or the call failed.
        /// </summary>
        /// <param name="policy">The mode in force, by the value that sets it.</param>
        public static int? WriteOwnFanCurve(uint fan, int policy)
        {
            if (fan is not (FanCurve.CpuFan or FanCurve.GpuFan)) return null;
            var answer = ReadFanCurve(fan, FanCurve.CurvesOf(policy));
            if (FanCurve.OwnBytes(answer) is { } own) return WriteCurve(fan, own);
            DebugLogger.Log($"[ACPI] fan 0x{fan:X8} has no curve of its own to send in mode {policy}: {(answer == null ? "no answer" : Convert.ToHexString(answer))}");
            return null;
        }

        private static int? WriteCurve(uint fan, byte[] curve)
        {
            var args = new byte[4 + curve.Length];
            BitConverter.GetBytes(fan).CopyTo(args, 0);
            curve.CopyTo(args, 4);
            var r = Call(DEVS, args);
            DebugLogger.Log($"[ACPI] set 0x{fan:X8} = {Convert.ToHexString(curve)} → {r?.ToString() ?? "no answer"}");
            return r;
        }

        public static bool IsPresent(uint device) => Get(device) is int v && (v & 0x00010000) != 0;

        public static bool Set(uint device, int value) => Write(device, value) == 1;

        /// <summary>Write a value and return the firmware's answer (1 = accepted), or null when the call itself failed.</summary>
        public static int? Write(uint device, int value)
        {
            // Some values of the older video memory setting can leave the device needing a hard reset: never sent.
            if (!AsusVideoMemory.MayWrite(device, value))
            {
                DebugLogger.Log($"[ACPI] set 0x{device:X8} = 0x{value:X} refused: not a video memory size the firmware takes safely");
                return null;
            }
            var args = new byte[8];
            BitConverter.GetBytes(device).CopyTo(args, 0);
            BitConverter.GetBytes(value).CopyTo(args, 4);
            var r = Call(DEVS, args);
            LogWrite(device, value, r, Environment.TickCount64);
            return r;
        }
    }
}

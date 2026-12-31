using Scarlett.Services.Power;
using System;
using System.Threading;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// The motion in the Legion Go's and Go 2's controllers: the commands that switch it on, and where it is in the
    /// report LegionButtons reads the buttons from. Both controllers have a gyroscope and an accelerometer, off as shipped.
    /// <para>Protocol facts only, in our own words. Commands and values: the Linux driver hid-lenovo-go and its ABI
    /// document (https://github.com/torvalds/linux/blob/master/drivers/hid/hid-lenovo-go.c), 2025 firmware: feature get
    /// 0x03 / set 0x04, sub 0x03, per controller (3 left, 4 right), 1 on, 2 off. Places in the report: InputPlumber
    /// (https://github.com/ShadowBlip/InputPlumber) and Handheld Daemon (https://github.com/hhd-dev/hhd). None of it has
    /// been tried by Scarlett. Older firmware has no read for it, so what it was could not be put back: it isn't used there.</para>
    /// </summary>
    internal static class LegionMotionReports
    {
        public const byte SubMotion = 0x03, On = 1, Off = 2;
        public const byte LeftController = 0x03, RightController = 0x04;

        /// <summary>Places relative to the front-button byte (<see cref="LegionButtons.FrontByteOf"/>).</summary>
        internal const int LeftPlaceAt = -6, RightPlaceAt = -5, LeftMotionAt = 16, RightMotionAt = 29;
        /// <summary>One controller's motion: a time stamp, three accelerometer values, then three gyroscope values from <see cref="GyroAt"/>.</summary>
        internal const int MotionLength = 13, GyroAt = 7;
        /// <summary>A place byte: 2 attached (seen on a Go 2), 3 detached (from the sources).</summary>
        internal const byte PlaceAttached = 2, PlaceDetached = 3;
        /// <summary>Signed 16-bit, high byte first, for ±2000 degrees a second.</summary>
        internal const double DegreesPerCount = 2000.0 / 32768;

        private static LegionCommand Command(string name, byte cmd, byte controller, params byte[] data)
        {
            var buf = new byte[LegionControllerReports.Length];
            buf[0] = LegionControllerReports.GoReportId;
            buf[2] = cmd;
            buf[3] = SubMotion;
            buf[4] = controller;
            data.CopyTo(buf, 5);
            return new(name, buf, cmd, SubMotion, ReplyDevice: controller);
        }

        private static string Name(byte controller) => controller == LeftController ? "left" : "right";

        public static LegionCommand Read(byte controller) =>
            Command($"read the {Name(controller)} controller's motion data", LegionControllerReports.GoGetFeature, controller);

        public static LegionCommand Set(byte controller, bool on) =>
            Command($"{Name(controller)} controller's motion data {(on ? "on" : "off")}", LegionControllerReports.GoSetFeature, controller, on ? On : Off);

        /// <summary>Whether a read says on or off; null for no answer or anything else.</summary>
        public static bool? IsOn(byte[]? data) => data is [On, ..] ? true : data is [Off, ..] ? false : null;

        public static ControllerPlace PlaceOf(byte value) => value switch
        {
            PlaceAttached => ControllerPlace.Attached,
            PlaceDetached => ControllerPlace.Detached,
            _ => ControllerPlace.Unknown,
        };

        /// <summary>One controller's gyroscope from its motion bytes, in the tablet's frame.</summary>
        public static GyroSample Gyro(ReadOnlySpan<byte> motion, LegionMotionAxes axes, double now)
        {
            Span<double> raw = stackalloc double[3];
            for (int i = 0; i < 3; i++)
                raw[i] = (short)(motion[GyroAt + 2 * i] << 8 | motion[GyroAt + 2 * i + 1]) * DegreesPerCount;
            return new GyroSample(raw[axes.X] * axes.SignX, raw[axes.Y] * axes.SignY, raw[axes.Z] * axes.SignZ, now);
        }
    }

    /// <summary>
    /// The controllers' latest motion, from the reports AllyButtons' Legion listener hands over while gyro aiming wants
    /// them (<see cref="Active"/>; nothing is decoded otherwise). A controller whose motion bytes repeat gives nothing
    /// new, so its last reading ages. One writer thread, any reader thread.
    /// </summary>
    internal sealed class LegionMotionReader
    {
        public static readonly LegionMotionReader Current = new();

        private readonly object _lock = new();
        private readonly byte[] _lastLeft = new byte[LegionMotionReports.MotionLength], _lastRight = new byte[LegionMotionReports.MotionLength];
        private ControllerMotion _left, _right;
        private int _leftReadings, _rightReadings;
        private volatile bool _active, _newFirmware;

        /// <summary>A reading arrived. Raised on the listener's thread.</summary>
        public event Action? Arrived;

        public bool Active
        {
            get => _active;
            set
            {
                if (_active == value) return;
                _active = value;
                if (!value) Forget();
            }
        }

        /// <summary>The controller that reports speaks the 2025 commands, the only ones the motion can be read back with.</summary>
        public bool NewFirmware => _newFirmware;

        public void ControllerFound(ushort vendorId, ushort productId) =>
            _newFirmware = LegionControllerReports.ProtocolFor(vendorId, productId) == LegionProtocol.Go2025;

        public ControllerMotion Left { get { lock (_lock) return _left; } }
        public ControllerMotion Right { get { lock (_lock) return _right; } }

        /// <summary>How many new readings each controller gave since the last call, for the log.</summary>
        public (int Left, int Right) TakeCounts() => (Interlocked.Exchange(ref _leftReadings, 0), Interlocked.Exchange(ref _rightReadings, 0));

        /// <summary>The controllers went away: nothing is known until they report again.</summary>
        public void Forget()
        {
            lock (_lock)
            {
                _left = _right = default;
                Array.Clear(_lastLeft);
                Array.Clear(_lastRight);
            }
        }

        /// <summary>One report as Windows delivers it, at <paramref name="now"/> (seconds, gyro aiming's clock).</summary>
        public void Report(LegionControllerKind kind, ReadOnlySpan<byte> report, double now) =>
            Report(kind, report, now, LegionMotionFacts.Left, LegionMotionFacts.Right);

        internal void Report(LegionControllerKind kind, ReadOnlySpan<byte> report, double now, LegionMotionAxes? leftAxes, LegionMotionAxes? rightAxes)
        {
            if (!_active || kind != LegionControllerKind.Detachable || LegionButtons.FrontByteOf(report) is not int front
                || report.Length < front + LegionMotionReports.RightMotionAt + LegionMotionReports.MotionLength) return;
            bool any;
            lock (_lock)
            {
                bool left = Take(report.Slice(front + LegionMotionReports.LeftMotionAt, LegionMotionReports.MotionLength),
                    report[front + LegionMotionReports.LeftPlaceAt], _lastLeft, leftAxes, now, ref _left);
                bool right = Take(report.Slice(front + LegionMotionReports.RightMotionAt, LegionMotionReports.MotionLength),
                    report[front + LegionMotionReports.RightPlaceAt], _lastRight, rightAxes, now, ref _right);
                if (left) Interlocked.Increment(ref _leftReadings);
                if (right) Interlocked.Increment(ref _rightReadings);
                any = left || right;
            }
            if (any) Arrived?.Invoke();
        }

        private static bool Take(ReadOnlySpan<byte> motion, byte place, byte[] last, LegionMotionAxes? axes, double now, ref ControllerMotion kept)
        {
            kept = kept with { Place = LegionMotionReports.PlaceOf(place) };
            // All zeros is what the bytes hold with the motion data off.
            if (axes is not { } map || motion.SequenceEqual(last) || motion.IndexOfAnyExcept((byte)0) < 0) return false;
            motion.CopyTo(last);
            kept = kept with { Sample = LegionMotionReports.Gyro(motion, map, now) };
            return true;
        }
    }
}

using Scarlett.Models;

namespace Scarlett.Services
{
    /// <summary>A gyroscope gyro aiming can follow as a mouse: the tablet's own (Windows' sensor), or one in a detachable controller.</summary>
    internal enum GyroSensor { Tablet, LeftController, RightController }

    /// <summary>Where a detachable controller is. Unknown while it is connecting, or when it says something Scarlett doesn't know.</summary>
    internal enum ControllerPlace { Unknown, Attached, Detached }

    /// <summary>One controller's motion: where it is, and its latest new reading in the Windows sensor frame of the tablet (null: none yet).</summary>
    internal readonly record struct ControllerMotion(ControllerPlace Place, GyroSample? Sample)
    {
        /// <summary>Whether it gave something new within <see cref="GyroSourcePicker.SilentAfter"/>.</summary>
        public bool Fresh(double now) => Sample is { } s && now - s.At <= GyroSourcePicker.SilentAfter;
    }

    /// <summary>
    /// Which gyroscope moves the view now, from the choice in gyro aiming's settings and what the controllers report.
    /// Automatic: the right controller once it is off the tablet; the left one when the right one is off but silent; the
    /// tablet otherwise, also with only the left one off, since the right one is still held with the tablet. A chosen
    /// controller is used attached or not. A controller with nothing to say is replaced by the tablet, without a message.
    /// A change waits until it has been the answer for <see cref="SettleFor"/> (a controller sliding off or on says
    /// several things on the way), unless the one in use went silent. Not thread-safe: the output thread owns it.
    /// </summary>
    internal sealed class GyroSourcePicker
    {
        /// <summary>Seconds.</summary>
        public const double SilentAfter = 0.15, SettleFor = 0.3;

        private bool _started;
        private GyroSensor _next;
        private double _nextSince;

        public GyroSensor Current { get; private set; }

        /// <summary>A new stream: the next answer counts at once.</summary>
        public void Reset() => _started = false;

        /// <summary>The sensor to use at <paramref name="now"/> (seconds, the samples' clock).</summary>
        /// <param name="attachedToo">Automatic takes the right controller's motion while it is attached as well (it is the same movement).</param>
        public GyroSensor Pick(GyroSource source, ControllerMotion left, ControllerMotion right, double now, bool attachedToo)
        {
            var wanted = Wanted(source, left, right, now, attachedToo);
            if (!_started)
            {
                _started = true;
                Current = _next = wanted;
                _nextSince = now;
                return Current;
            }
            if (wanted != _next)
            {
                _next = wanted;
                _nextSince = now;
            }
            bool silent = Current switch
            {
                GyroSensor.LeftController => !left.Fresh(now),
                GyroSensor.RightController => !right.Fresh(now),
                _ => false,
            };
            if (_next != Current && (silent || now - _nextSince >= SettleFor)) Current = _next;
            return Current;
        }

        /// <summary>The answer for this moment alone, before any settling.</summary>
        internal static GyroSensor Wanted(GyroSource source, ControllerMotion left, ControllerMotion right, double now, bool attachedToo)
        {
            bool leftFresh = left.Fresh(now), rightFresh = right.Fresh(now);
            switch (source)
            {
                case GyroSource.LeftController: return leftFresh ? GyroSensor.LeftController : GyroSensor.Tablet;
                case GyroSource.RightController: return rightFresh ? GyroSensor.RightController : GyroSensor.Tablet;
                case GyroSource.Tablet: return GyroSensor.Tablet;
            }
            if (right.Place == ControllerPlace.Detached)
            {
                if (rightFresh) return GyroSensor.RightController;
                if (left.Place == ControllerPlace.Detached && leftFresh) return GyroSensor.LeftController;
            }
            return attachedToo && right.Place == ControllerPlace.Attached && rightFresh ? GyroSensor.RightController : GyroSensor.Tablet;
        }
    }
}

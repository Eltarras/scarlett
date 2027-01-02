using System;

namespace Scarlett.Services
{
    // One bounded summary per game. A closed game alone is not evidence of a crash.
    public sealed class ResumeHealth
    {
        public enum Sample { Unknown, Answered, Timeout, Ended }

        public Sample Last { get; set; }
        public int ConsecutiveTimeouts { get; set; }
        public DateTime CheckedUtc { get; set; }

        internal bool RecommendExclusion => ConsecutiveTimeouts >= 2;

        internal static Sample Evaluate(Sample first, Sample second) => (first, second) switch
        {
            (_, Sample.Ended) => Sample.Ended,
            (_, Sample.Answered) => Sample.Answered,
            (Sample.Timeout, Sample.Timeout) => Sample.Timeout,
            _ => Sample.Unknown
        };

        // Only paired timeouts on separate wakes count. An inconclusive observation changes nothing.
        internal bool Record(Sample result, DateTime now)
        {
            if (result == Sample.Unknown) return false;
            Last = result;
            CheckedUtc = now;
            if (result == Sample.Timeout) ConsecutiveTimeouts = Math.Clamp(ConsecutiveTimeouts, 0, 99) + 1;
            else if (result == Sample.Answered) ConsecutiveTimeouts = 0;
            return true;
        }
    }
}

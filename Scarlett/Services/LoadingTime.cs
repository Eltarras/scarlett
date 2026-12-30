using Scarlett.Surfaces;
using System;

namespace Scarlett.Services
{
    /// <summary>What the loading screen says about time and progress: only what is known. No WinUI here.</summary>
    internal static class LoadingTime
    {
        /// <summary>Most starts are over before this; a clock would only make them look slow.</summary>
        internal static readonly TimeSpan From = TimeSpan.FromSeconds(10);

        /// <summary>The bar shows. In the quieter look only for progress that something reported; it never stands for a guess.</summary>
        public static bool Bar(bool quiet, double? done) => !quiet || done != null;

        /// <summary>The time since Play, "0:14"; nothing for the first ten seconds.</summary>
        public static string Line(TimeSpan elapsed) => elapsed < From ? "" : OngoingStart.Time(elapsed);
    }
}

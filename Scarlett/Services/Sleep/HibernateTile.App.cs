using System.Diagnostics;

namespace Scarlett.Services.Sleep
{
    internal static partial class HibernateTile
    {
        /// <summary>Whether the tile is there now. Read each time the menu is built, so a change of channel counts at once.</summary>
        public static bool Shown =>
            Offered(Hibernation.Available, (Power.AllyModel.Current ?? Power.AllyModel.Unrecognized)?.BoardPrefix, ExperimentalFeatures.Channel);

        /// <summary>
        /// Forza Horizon 6 is open, running or suspended, in any store's copy. It closes by itself after most sleeps longer than
        /// a couple of minutes, hibernated or not, and nothing Scarlett does prevents it.
        /// </summary>
        public static bool ForzaOpen()
        {
            try
            {
                var found = Process.GetProcessesByName("ForzaHorizon6");
                foreach (var process in found) process.Dispose();
                return found.Length > 0;
            }
            catch { return false; }
        }
    }
}

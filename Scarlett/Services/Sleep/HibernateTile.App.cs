namespace Scarlett.Services.Sleep
{
    internal static partial class HibernateTile
    {
        // Read once: it doesn't change without a change in Windows' power settings, and then the next start sees it.
        private static readonly System.Lazy<bool> OnlyFastStartup = new(() => PowerActions.OnlyFastStartupFile);

        /// <summary>Whether the tile is there now. Read each time the menu is built, so a change of channel counts at once.</summary>
        public static bool Shown =>
            Offered(Hibernation.Available && !OnlyFastStartup.Value, (Power.AllyModel.Current ?? Power.AllyModel.Unrecognized)?.BoardPrefix, ExperimentalFeatures.Channel);
    }
}

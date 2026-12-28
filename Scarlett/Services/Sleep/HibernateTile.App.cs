namespace Scarlett.Services.Sleep
{
    internal static partial class HibernateTile
    {
        /// <summary>Whether the tile is there now. Read each time the menu is built, so a change of channel counts at once.</summary>
        public static bool Shown =>
            Offered(Hibernation.Available, (Power.AllyModel.Current ?? Power.AllyModel.Unrecognized)?.BoardPrefix, ExperimentalFeatures.Channel);
    }
}

using Windows.Networking.Connectivity;

namespace Scarlett.Services.Updates
{
    /// <summary>What a download nobody asked for has to know of the connection.</summary>
    internal static class Connection
    {
        /// <summary>Paid by use, near its limit or roaming; no connection counts too.</summary>
        public static bool Metered()
        {
            try
            {
                var cost = NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost();
                return cost == null || cost.NetworkCostType is not (NetworkCostType.Unrestricted or NetworkCostType.Unknown)
                    || cost.Roaming || cost.OverDataLimit;
            }
            catch { return true; }
        }
    }
}

using System;
using System.Globalization;

namespace Scarlett.Tests
{
    /// <summary>
    /// The regional settings a test runs with. Text the player reads follows the PC's ("45.7 GB", "45,7 GB"), so a test that
    /// expects such a text says which settings it means; else it fails on a PC with other ones.
    /// </summary>
    internal static class RegionalSettings
    {
        public static void With(string culture, Action test)
        {
            var before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo(culture);
                test();
            }
            finally { CultureInfo.CurrentCulture = before; }
        }
    }
}

using Microsoft.Windows.ApplicationModel.Resources;
using System;
using System.Globalization;

namespace Scarlett.Services
{
    internal static class L10n
    {
        private static readonly Lazy<ResourceLoader> Loader = new(() => new ResourceLoader());

        internal static string Get(string key) => Loader.Value.GetString(key);

        internal static string Format(string key, params object?[] values) =>
            string.Format(CultureInfo.CurrentCulture, Get(key), values);
    }
}

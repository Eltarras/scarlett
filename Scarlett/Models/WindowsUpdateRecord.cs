using System;

namespace Scarlett.Models
{
    /// <summary>A Windows update installed from Scarlett with a restart due: looked at again once Windows has restarted.</summary>
    public sealed class WindowsUpdateRecord
    {
        /// <summary>Windows Update's ID of it.</summary>
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        /// <summary>When it was installed (UTC).</summary>
        public DateTime At { get; set; }
        /// <summary>The run of Windows it was installed in (DriverUpdates.BootNow).</summary>
        public string Boot { get; set; } = "";
    }
}

namespace Scarlett.Models
{
    /// <summary>A driver installed with a restart due: looked at again once Windows has restarted, to say what is really running.</summary>
    public sealed class DriverInstallRecord
    {
        /// <summary>DriverPackage.Key; empty for an earlier driver put back.</summary>
        public string Key { get; set; } = "";
        public string Title { get; set; } = "";
        public string InstanceId { get; set; } = "";
        /// <summary>The device's version before, and the one installed.</summary>
        public string? Before { get; set; }
        public string Offered { get; set; } = "";
        /// <summary>Its version says whether the driver was installed (DriverChecks.Judged).</summary>
        public bool Judged { get; set; }
        /// <summary>It had a driver from outside Windows: back on Windows' own basic one means it has lost it.</summary>
        public bool HadMakersDriver { get; set; }
        /// <summary>The run of Windows it was installed in (DriverUpdates.BootNow).</summary>
        public string Boot { get; set; } = "";
    }
}

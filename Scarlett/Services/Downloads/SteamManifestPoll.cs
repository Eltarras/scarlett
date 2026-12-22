namespace Scarlett.Services.Downloads
{
    /// <summary>
    /// Whether Steam dropped a download, from looks at its manifest a second and a half apart. Steam rewrites that file
    /// while it works, so one look can find it missing, or locked, in the middle of a healthy download.
    /// </summary>
    internal sealed class SteamManifestPoll
    {
        /// <summary>This many looks in a row without the file mean Steam removed it.</summary>
        public const int Looks = 3;

        private int _missing;

        /// <summary>One look. True when the file has been gone long enough to say Steam removed the install.</summary>
        /// <param name="there">The file is there, whether or not it could be read just now.</param>
        public bool Removed(bool there)
        {
            _missing = there ? 0 : _missing + 1;
            return _missing >= Looks;
        }
    }
}

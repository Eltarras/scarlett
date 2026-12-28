using Scarlett.Services.ScreenLights;
using System;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// An Ally's rings for Match the screen in games: plain colours for the rings' halves (<see cref="StickLightingReports.ZoneColour"/>),
    /// on a handle to the controller that is kept while they change (<see cref="AllyController.LightingSession"/>).
    /// </summary>
    internal sealed class AllyScreenLights : IScreenLights
    {
        internal static readonly AllyScreenLights Instance = new();

        private readonly AllyController.LightingSession _session = new();

        private AllyScreenLights() { }

        public bool SidesApart => true;

        public LightWrite Start(LightBytes left, LightBytes right)
        {
            try
            {
                var reports = StickLightingReports.ScreenStart(left, right);
                if (AllyController.Send(reports, "screen colours") is not { } taken) return LightWrite.Missing;
                // As AllyAuraLights: the reports on the other id are the level's second way in, which not every Ally takes.
                for (int i = 0; i < reports.Count; i++)
                    if (!taken[i] && reports[i][0] == StickLightingReports.ReportId) return LightWrite.Refused;
                return LightWrite.Taken;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[ScreenLights] the first colours weren't sent: {ex.Message}");
                return LightWrite.Missing;
            }
        }

        public LightWrite Change((LightBytes Left, LightBytes Right) shown, LightBytes left, LightBytes right) =>
            _session.Write(StickLightingReports.ScreenChange(shown, left, right));

        /// <summary>For the buttons test only: the same with "set" after it, to see whether the lights need that.</summary>
        internal LightWrite ChangeAndSet((LightBytes Left, LightBytes Right) shown, LightBytes left, LightBytes right) =>
            _session.Write([.. StickLightingReports.ScreenChange(shown, left, right), StickLightingReports.Set()]);

        public void Rest() => _session.Rest();
    }
}

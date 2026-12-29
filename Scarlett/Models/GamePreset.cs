namespace Scarlett.Models
{
    /// <summary>
    /// A game's own settings (Game preset), kept by game key in <see cref="ScarlettSettingsData.GamePresets"/>. While it is
    /// on, Scarlett puts these in force whenever the game is the one running, and puts the normal settings back when it
    /// leaves; changes made on Command Center while it is on are saved here. Off, it is kept as it is, so turning it on
    /// again brings it back. Services.GamePresetRules has the rules, Services.GamePresets applies them.
    /// </summary>
    public sealed class GamePreset
    {
        /// <summary>The game uses this preset. Off: it uses the normal settings, and the preset waits.</summary>
        public bool On { get; set; }
        /// <summary>Power limit (W) on battery: 0 = Windows decides, -1 = the normal limit.</summary>
        public int WattsBattery { get; set; } = -1;
        /// <summary>Power limit (W) plugged in: 0 = Windows decides, -1 = the normal limit.</summary>
        public int WattsPlugged { get; set; } = -1;
        /// <summary>Frame rate limit (FPS, 0 = off); null = the normal limit.</summary>
        public int? FrameLimit { get; set; }
        /// <summary>The way of control on battery (a Services.Power.PowerWays id); null = Manual.</summary>
        public string? WayBattery { get; set; }
        /// <summary>The way of control plugged in (a Services.Power.PowerWays id); null = Manual.</summary>
        public string? WayPlugged { get; set; }
        /// <summary>Dynamic's frame rate target on battery (FPS); 0 = never chosen.</summary>
        public int DynamicFpsBattery { get; set; }
        /// <summary>Dynamic's frame rate target plugged in (FPS); 0 = never chosen.</summary>
        public int DynamicFpsPlugged { get; set; }
        /// <summary>
        /// On battery the power follows the normal settings ("Use normal" in the editor): the way, Dynamic's target and the
        /// limit. Services.GamePresets copies the normal way and target into <see cref="WayBattery"/> and
        /// <see cref="DynamicFpsBattery"/> while this is set (the limit is -1), so whatever reads those fields reads the
        /// normal ones. Missing in older settings: false.
        /// </summary>
        public bool NormalPowerBattery { get; set; }
        /// <summary>The same plugged in (<see cref="NormalPowerBattery"/>).</summary>
        public bool NormalPowerPlugged { get; set; }
        /// <summary>
        /// Battery life's play time (minutes; 0 = none chosen): when the game is started with Battery life as its way on
        /// battery, the device's end time becomes the start plus this (GamePresetRules.PlayTimeAtLaunch).
        /// </summary>
        public int PlayMinutes { get; set; }
        /// <summary>The screen, the graphics driver's features, CPU boost and the fan mode. Never null.</summary>
        public PresetValues Values { get; set; } = new();
    }

    /// <summary>What the screen's variable refresh rate (VRR; AMD's FreeSync) goes with. Services.VrrRules has the rules.</summary>
    public enum Vrr
    {
        /// <summary>FreeSync off: the screen keeps the refresh rate chosen.</summary>
        Off,
        /// <summary>"VRR" as the refresh rate: FreeSync on, at the highest rate the screen has.</summary>
        On,
        /// <summary>FreeSync on below the highest rate, as something other than Scarlett set it: shown as that rate, and left on.</summary>
        Kept,
    }

    /// <summary>
    /// The settings a game preset holds besides its power and frame rate limits, each one device-wide: the screen's
    /// resolution and refresh rate with VRR, RSR and its sharpness, FSR 4, AFMF, CPU boost, Stop boosting and the fan mode. Also how the normal
    /// settings are kept while a preset is in force (<see cref="ScarlettSettingsData.GamePresetNormal"/>). Null: not
    /// held (the device doesn't have it, or it couldn't be read), so nothing is written for it.
    /// </summary>
    public sealed class PresetValues
    {
        public int? Width { get; set; }
        public int? Height { get; set; }
        /// <summary>Hz.</summary>
        public int? RefreshRate { get; set; }
        /// <summary>Goes with <see cref="RefreshRate"/>. Null in a preset that has a rate: chosen before Scarlett knew VRR.</summary>
        public Vrr? Vrr { get; set; }
        public bool? Rsr { get; set; }
        /// <summary>RSR's sharpness, on the driver's own scale.</summary>
        public int? RsrSharpness { get; set; }
        public bool? Fsr4 { get; set; }
        /// <summary>AMD Fluid Motion Frames (the driver's frame generation).</summary>
        public bool? FrameGen { get; set; }
        public bool? CpuBoost { get; set; }
        /// <summary>
        /// Stop boosting (ScarlettSettingsData.StopBoosting): the power limit without a boost above it. Unlike the others, a
        /// new preset has none of its own and follows Settings until the player chooses it for the game.
        /// </summary>
        public bool? StopBoosting { get; set; }
        /// <summary>A fan mode id of the device's (IThermalControl.Choices).</summary>
        public string? FanMode { get; set; }

        public PresetValues Copy() => (PresetValues)MemberwiseClone();
    }
}

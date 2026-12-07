namespace Scarlett.Models
{
    /// <summary>A controller button Scarlett can bind (the Ally's back buttons included; Nothing = no controller output).</summary>
    public enum GamepadInputId
    {
        A, B, X, Y,
        LB, RB,
        LT, RT,
        LS, RS,
        DPadUp, DPadDown, DPadLeft, DPadRight,
        LStick, RStick,
        /// <summary>The Ally's back buttons (the controller chip calls them M2 / M1).</summary>
        BackLeft, BackRight,
        /// <summary>As a controller output: the button sends nothing.</summary>
        Nothing,
        /// <summary>
        /// The View and Menu buttons: only the Desktop map gives them functions (DesktopMap). Added after Nothing so the
        /// values saved for the older members stay what they were.
        /// </summary>
        View, Menu
    }
}

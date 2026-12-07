using Scarlett.Models;

namespace Scarlett.Services
{
    /// <summary>
    /// The Desktop map's names for people: buttons, functions, stick modes. Apart from <see cref="DesktopMap"/> because
    /// these read the resources, which the tests can't load.
    /// </summary>
    internal static class DesktopMapNames
    {
        /// <summary>Short button name: "A", "LB", "D-pad left", "View", "Menu".</summary>
        public static string Button(GamepadInputId id) => id switch
        {
            GamepadInputId.View => L10n.Get("DesktopButtonView"),
            GamepadInputId.Menu => L10n.Get("DesktopButtonMenu"),
            _ => ControllerMap.ButtonLabel(id),
        };

        /// <summary>"Enter", "Alt + Left", "Left click", "On-screen keyboard", "Nothing".</summary>
        public static string Function(DesktopFunction function) => DesktopMap.KindOf(function) switch
        {
            DesktopFunctionKind.Key => ControllerMap.KeyName(function.Key),
            DesktopFunctionKind.Mouse => Mouse(function.Mouse!),
            DesktopFunctionKind.Action => ControllerMap.ActionName(function.Action!),
            _ => L10n.Get("Nothing"),
        };

        /// <summary>A button's function in the settings in use, as one line.</summary>
        public static string Function(DesktopControlsSettings settings, GamepadInputId id) => Function(DesktopMap.Get(settings, id));

        public static string Mouse(string function) => function switch
        {
            DesktopMap.LeftClick => L10n.Get("DesktopMouseLeftClick"),
            DesktopMap.RightClick => L10n.Get("DesktopMouseRightClick"),
            DesktopMap.MiddleClick => L10n.Get("DesktopMouseMiddleClick"),
            _ => L10n.Get("DesktopMouseSlowPointer"),
        };

        public static string StickMode(string mode) => mode switch
        {
            DesktopMap.StickPointer => L10n.Get("DesktopStickPointer"),
            DesktopMap.StickScroll => L10n.Get("DesktopStickScroll"),
            DesktopMap.StickArrows => L10n.Get("DesktopStickArrows"),
            _ => L10n.Get("Nothing"),
        };
    }
}

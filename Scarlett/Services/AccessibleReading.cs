using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    /// <summary>
    /// Reads the pages in another program's window through Windows' older accessibility interface (IAccessible), and presses
    /// a button there. Steam's window needs it: tried on its client of December 2026, UI Automation (<see cref="UiaReading"/>)
    /// finds nothing there, with or without Steam's own switch for it, and this one finds every button by name without any.
    /// A page describes itself only once it has been asked (<see cref="Wake"/>), and takes a moment for it. Each call waits for the other
    /// program: never from the UI thread. Holds on to what it found until it is disposed.
    /// </summary>
    internal sealed class AccessibleReading : IDisposable
    {
        /// <summary>The window a page is drawn in, in programs made with Chromium.</summary>
        private const string PageClass = "Chrome_RenderWidgetHostHWND", BrowserClass = "Chrome_WidgetWin_1";
        private const int Link = 30, Graphic = 40, MostElements = 8000, MostChildren = 2000, Deepest = 80;

        private readonly List<IAccessible> _objects = new();
        private readonly List<ReadElement> _elements = new();

        public IReadOnlyList<ReadElement> Elements => _elements;

        /// <summary>There was more than could be read in the time.</summary>
        public bool CutOff { get; private set; }

        /// <summary>
        /// Says hello to the browser windows and the pages in them and asks what they are, as a screen reader does first:
        /// Chromium describes what is in a page only from then on. Both are needed, tried on Steam's window (asking alone
        /// left it asleep) and on Edge's (the hello alone, or asking only the page, did). It keeps doing so for as long as it
        /// likes, which costs the program memory.
        /// </summary>
        public static void Wake(IntPtr window)
        {
            foreach (var part in Parts(window, BrowserClass).Concat(Parts(window, PageClass)))
            {
                SendMessageTimeout(part, 0x003D /* WM_GETOBJECT */, IntPtr.Zero, 1 /* Chromium's own ID, for this */, 0x2 /* SMTO_ABORTIFHUNG */, 300, out _);
                if (Root(part) is { } root)
                {
                    Role(root);
                    Name(root);
                    root.get_accChildCount(out _);
                    Release(root);
                }
            }
        }

        private static IAccessible? Root(IntPtr page)
        {
            var id = typeof(IAccessible).GUID;
            return AccessibleObjectFromWindow(page, 0xFFFFFFFC /* OBJID_CLIENT */, ref id, out var root) >= 0 ? root : null;
        }

        /// <summary>Everything in the window's pages, in their order.</summary>
        /// <param name="until">When to stop, whatever is left.</param>
        public static AccessibleReading Of(IntPtr window, DateTime until)
        {
            var reading = new AccessibleReading();
            foreach (var page in Parts(window, PageClass))
                if (Root(page) is { } root) reading.Walk(root, -1, 0, until);
            return reading;
        }

        private void Walk(IAccessible element, int parent, int depth, DateTime until)
        {
            if (_elements.Count >= MostElements || depth > Deepest || DateTime.UtcNow > until) { CutOff = true; Release(element); return; }
            int at = _elements.Count;
            _objects.Add(element);
            int role = Role(element);
            // Only what a question is made of needs its words; each costs a trip to the other program.
            bool says = role is ReadElement.PushButton or ReadElement.StaticText;
            _elements.Add(new ReadElement(role, says ? Name(element) ?? "" : "", role == ReadElement.PushButton ? State(element) : 0, parent));
            if (says || role is Link or Graphic) return;
            if (element.get_accChildCount(out int count) < 0 || count <= 0) return;
            if (count > MostChildren) { CutOff = true; return; }
            var children = new object?[count];
            if (AccessibleChildren(element, 0, count, children, out int got) < 0) return;
            for (int i = 0; i < got; i++)
                if (children[i] is IAccessible child) Walk(child, at, depth + 1, until);
        }

        /// <summary>The element is still in the window, saying what it said.</summary>
        public bool StillThere(int at)
        {
            var was = _elements[at];
            var now = new ReadElement(Role(_objects[at]), Name(_objects[at]) ?? "", State(_objects[at]), was.Parent);
            return now.Role == was.Role && now.Label == was.Label && now.Label.Length > 0 && (was.Role != ReadElement.PushButton || now.Pressable);
        }

        /// <summary>
        /// The button has something a press does. Chromium works that out only from the first time it is asked, a moment
        /// later, and until then it takes a press and does nothing with it (tried): a button is pressed only once this is true.
        /// </summary>
        public bool CanPress(int at) => _objects[at].get_accDefaultAction(0, out var action) >= 0 && !string.IsNullOrEmpty(action);

        /// <summary>Presses the button, once. The window stays where it is. Whether the press was taken: not that it did anything.</summary>
        public bool Press(int at) => CanPress(at) && _objects[at].accDoDefaultAction(0) >= 0;

        public void Dispose()
        {
            for (int i = _objects.Count - 1; i >= 0; i--) Release(_objects[i]);
            _objects.Clear();
        }

        private static List<IntPtr> Parts(IntPtr window, string kind)
        {
            var parts = new List<IntPtr>();
            var name = new char[64];
            EnumChildWindows(window, (child, _) =>
            {
                int length = GetClassName(child, name, name.Length);
                if (IsWindowVisible(child) && new string(name, 0, Math.Max(0, length)) == kind) parts.Add(child);
                return true;
            }, IntPtr.Zero);
            return parts;
        }

        private static int Role(IAccessible element) => element.get_accRole(0, out var role) >= 0 && role is int n ? n : 0;
        private static int State(IAccessible element) => element.get_accState(0, out var state) >= 0 && state is int n ? n : -1;
        private static string? Name(IAccessible element) => element.get_accName(0, out var name) >= 0 ? name : null;

        private static void Release(object com)
        {
            try { Marshal.ReleaseComObject(com); }
            catch { }
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint milliseconds, out IntPtr result);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, [Out] char[] name, int max);
        [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint objectId, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IAccessible? found);
        [DllImport("oleacc.dll")] private static extern int AccessibleChildren(IAccessible container, int start, int count,
            [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Struct, SizeParamIndex = 2)] object?[] children, out int got);

        // In oleacc.h's order up to the last one called. The slots not called only keep the order.
        [ComImport, Guid("618736e0-3c3d-11cf-810c-00aa00389b71"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IAccessible
        {
            void get_accParent();
            [PreserveSig] int get_accChildCount(out int count);
            void get_accChild();
            [PreserveSig] int get_accName([MarshalAs(UnmanagedType.Struct)] object child, [MarshalAs(UnmanagedType.BStr)] out string? name);
            void get_accValue();
            void get_accDescription();
            [PreserveSig] int get_accRole([MarshalAs(UnmanagedType.Struct)] object child, [MarshalAs(UnmanagedType.Struct)] out object? role);
            [PreserveSig] int get_accState([MarshalAs(UnmanagedType.Struct)] object child, [MarshalAs(UnmanagedType.Struct)] out object? state);
            void get_accHelp();
            void get_accHelpTopic();
            void get_accKeyboardShortcut();
            void get_accFocus();
            void get_accSelection();
            [PreserveSig] int get_accDefaultAction([MarshalAs(UnmanagedType.Struct)] object child, [MarshalAs(UnmanagedType.BStr)] out string? action);
            void accSelect();
            void accLocation();
            void accNavigate();
            void accHitTest();
            [PreserveSig] int accDoDefaultAction([MarshalAs(UnmanagedType.Struct)] object child);
        }
    }
}

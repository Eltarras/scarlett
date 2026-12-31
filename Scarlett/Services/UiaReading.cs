using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    /// <summary>An element of another program's window, as Windows' accessibility interface describes it.</summary>
    /// <param name="Rect">Left, top, width and height on screen; null when it has no size.</param>
    /// <param name="Help">What it says beside its name, as the note under a command link.</param>
    /// <param name="IsWindow">It has a window of its own.</param>
    internal sealed record UiaElement(object Element, int Type, string Name, string Id, bool Enabled, bool Offscreen, double[]? Rect, string Help, bool IsWindow);

    /// <summary>
    /// Reads other programs' windows through UI Automation, the interface screen readers use, and presses a button there.
    /// One reading holds on to what it found until it is disposed. Each call waits for the other program: never from the UI
    /// thread.
    /// </summary>
    internal sealed class UiaReading : IDisposable
    {
        // Control types (UIAutomationClient.h).
        public const int ButtonType = 50000, HyperlinkType = 50005, ImageType = 50006, TextType = 50020, GroupType = 50026,
            SplitButtonType = 50031, PaneType = 50033, HeaderType = 50034;

        private readonly IUIAutomation _automation;
        private readonly IUIAutomationCondition _all;
        private readonly IUIAutomationCacheRequest _cache;
        private readonly List<object> _held = new();

        private UiaReading(IUIAutomation automation, IUIAutomationCondition all, IUIAutomationCacheRequest cache) =>
            (_automation, _all, _cache) = (automation, all, cache);

        /// <summary>Null when Windows doesn't offer it, with <paramref name="problem"/> for the log.</summary>
        public static UiaReading? Open(out string problem)
        {
            problem = "";
            var automation = CreateAutomation();
            if (automation == null) { problem = "UI Automation unavailable"; return null; }
            IUIAutomationCondition? all = null;
            IUIAutomationCacheRequest? cache = null;
            if (automation.CreateTrueCondition(out all) < 0 || all == null) problem = "no condition";
            // One trip to the other program for the whole window: every property needed comes back with the elements.
            else if (automation.CreateCacheRequest(out cache) < 0 || cache == null) problem = "no cache request";
            if (problem.Length > 0 || all == null || cache == null)
            {
                Release(cache);
                Release(all);
                Release(automation);
                return null;
            }
            foreach (var property in CachedProperties) cache.AddProperty(property);
            return new UiaReading(automation, all, cache);
        }

        /// <summary>Everything in the window, in its order. Empty when it can't be read.</summary>
        public List<UiaElement> Read(IntPtr window)
        {
            var read = new List<UiaElement>();
            if (_automation.ElementFromHandle(window, out var root) < 0 || root == null) return read;
            _held.Add(root);
            if (root.FindAllBuildCache(4 /* TreeScope_Descendants */, _all, _cache, out var found) < 0 || found == null) return read;
            _held.Add(found);
            found.get_Length(out int length);
            for (int i = 0; i < length; i++)
            {
                if (found.GetElement(i, out var element) < 0 || element == null) continue;
                _held.Add(element);
                read.Add(new UiaElement(element, Number(element, ControlTypeProperty), Text(element, NameProperty), Text(element, AutomationIdProperty),
                    Flag(element, IsEnabledProperty), Flag(element, IsOffscreenProperty), Rect(element),
                    Text(element, HelpTextProperty), Number(element, NativeWindowHandleProperty) != 0));
            }
            return read;
        }

        /// <summary>Presses an element found here. Null when it can't be pressed; otherwise whether the press was taken.</summary>
        public static bool? Press(UiaElement element)
        {
            if (((IUIAutomationElement)element.Element).GetCurrentPattern(InvokePatternId, out var pattern) < 0 || pattern is not IUIAutomationInvokePattern invoke)
            {
                Release(pattern);
                return null;
            }
            int hr = invoke.Invoke();
            Release(invoke);
            return hr >= 0;
        }

        public void Dispose()
        {
            for (int i = _held.Count - 1; i >= 0; i--) Release(_held[i]);
            _held.Clear();
            Release(_cache);
            Release(_all);
            Release(_automation);
        }

        private static string Text(IUIAutomationElement element, int property) =>
            element.GetCachedPropertyValue(property, out var value) >= 0 && value is string s ? s : "";

        private static int Number(IUIAutomationElement element, int property) =>
            element.GetCachedPropertyValue(property, out var value) >= 0 && value is int n ? n : 0;

        private static bool Flag(IUIAutomationElement element, int property) =>
            element.GetCachedPropertyValue(property, out var value) >= 0 && value is bool b && b;

        private static double[]? Rect(IUIAutomationElement element) =>
            element.GetCachedPropertyValue(BoundingRectangleProperty, out var value) >= 0 && value is double[] { Length: 4 } r && r[2] > 0 && r[3] > 0 ? r : null;

        private static IUIAutomation? CreateAutomation()
        {
            foreach (var clsid in new[] { CUIAutomation8, CUIAutomation })
            {
                object? created = null;
                try
                {
                    var type = Type.GetTypeFromCLSID(clsid);
                    created = type != null ? Activator.CreateInstance(type) : null;
                    if (created is IUIAutomation automation) return automation;
                }
                catch { }
                Release(created);
            }
            return null;
        }

        private static void Release(object? com)
        {
            try { if (com != null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com); }
            catch { }
        }

        private static readonly Guid CUIAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
        private static readonly Guid CUIAutomation8 = new("e22ad333-b25f-460c-83d0-0581107395c9");

        // Property and pattern ids (UIAutomationClient.h).
        private const int BoundingRectangleProperty = 30001, ControlTypeProperty = 30003, NameProperty = 30005, IsEnabledProperty = 30010,
            AutomationIdProperty = 30011, HelpTextProperty = 30013, NativeWindowHandleProperty = 30020, IsOffscreenProperty = 30022;
        private static readonly int[] CachedProperties =
            { BoundingRectangleProperty, ControlTypeProperty, NameProperty, IsEnabledProperty, AutomationIdProperty, HelpTextProperty, NativeWindowHandleProperty, IsOffscreenProperty };
        private const int InvokePatternId = 10000;

        // Every interface lists its slots in UIAutomationClient.h's order up to the last one called. The slots not called
        // are placeholders that only keep the order (they are never called, so their signatures do not matter).

        [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomation
        {
            void CompareElements();
            void CompareRuntimeIds();
            void GetRootElement();
            [PreserveSig] int ElementFromHandle(IntPtr hwnd, out IUIAutomationElement? element);
            void ElementFromPoint();
            void GetFocusedElement();
            void GetRootElementBuildCache();
            void ElementFromHandleBuildCache();
            void ElementFromPointBuildCache();
            void GetFocusedElementBuildCache();
            void CreateTreeWalker();
            void get_ControlViewWalker();
            void get_ContentViewWalker();
            void get_RawViewWalker();
            void get_RawViewCondition();
            void get_ControlViewCondition();
            void get_ContentViewCondition();
            [PreserveSig] int CreateCacheRequest(out IUIAutomationCacheRequest? cacheRequest);
            [PreserveSig] int CreateTrueCondition(out IUIAutomationCondition? condition);
        }

        [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationElement
        {
            void SetFocus();
            void GetRuntimeId();
            void FindFirst();
            void FindAll();
            void FindFirstBuildCache();
            [PreserveSig] int FindAllBuildCache(int scope, IUIAutomationCondition condition, IUIAutomationCacheRequest cacheRequest, out IUIAutomationElementArray? found);
            void BuildUpdatedCache();
            void GetCurrentPropertyValue();
            void GetCurrentPropertyValueEx();
            [PreserveSig] int GetCachedPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object? value);
            void GetCachedPropertyValueEx();
            void GetCurrentPatternAs();
            void GetCachedPatternAs();
            [PreserveSig] int GetCurrentPattern(int patternId, [MarshalAs(UnmanagedType.IUnknown)] out object? pattern);
        }

        [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationElementArray
        {
            [PreserveSig] int get_Length(out int length);
            [PreserveSig] int GetElement(int index, out IUIAutomationElement? element);
        }

        [ComImport, Guid("b32a92b5-bc25-4078-9c08-d7ee95c48e03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationCacheRequest
        {
            [PreserveSig] int AddProperty(int propertyId);
        }

        [ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationCondition { }

        [ComImport, Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationInvokePattern
        {
            [PreserveSig] int Invoke();
        }
    }
}

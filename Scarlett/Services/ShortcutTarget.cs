using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Scarlett.Services
{
    /// <summary>Reads the program a Windows shortcut (.lnk) points at, and what it passes on to it; or writes one.</summary>
    public static class ShortcutTarget
    {
        /// <summary>The shortcut's target path, or null when it can't be read (or points at no file, e.g. a Store app).</summary>
        public static string? Resolve(string lnk) => Read(lnk, link =>
        {
            var path = new StringBuilder(1024);
            link.GetPath(path, path.Capacity, IntPtr.Zero, 0x4 /* SLGP_RAWPATH */);
            return Environment.ExpandEnvironmentVariables(path.ToString());
        });

        /// <summary>What the shortcut passes on to its program, or null when it passes nothing or can't be read.</summary>
        public static string? Arguments(string lnk) => Read(lnk, link =>
        {
            var arguments = new StringBuilder(1024);
            link.GetArguments(arguments, arguments.Capacity);
            return arguments.ToString().Trim();
        });

        /// <summary>
        /// Write a shortcut (over an older one) that starts a program minimized, without giving it the front, as far as the
        /// program goes by that. Throws when it can't be written.
        /// </summary>
        public static void WriteMinimized(string lnk, string program, string arguments)
        {
            var link = new ShellLink();
            try
            {
                var l = (IShellLinkW)link;
                l.SetPath(program);
                l.SetArguments(arguments);
                l.SetWorkingDirectory(System.IO.Path.GetDirectoryName(program) ?? "");
                l.SetShowCmd(7 /* SW_SHOWMINNOACTIVE */);
                ((IPersistFile)link).Save(lnk, false);
            }
            finally { Marshal.ReleaseComObject(link); }
        }

        private static string? Read(string lnk, Func<IShellLinkW, string> ask)
        {
            object? link = null;
            try
            {
                link = new ShellLink();
                ((IPersistFile)link).Load(lnk, 0 /* STGM_READ */);
                return ask((IShellLinkW)link) is { Length: > 0 } answer ? answer : null;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Launch] couldn't read shortcut {lnk}: {ex.Message}");
                return null;
            }
            finally
            {
                if (link != null) Marshal.ReleaseComObject(link);
            }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
            // In the order Windows has them, used or not.
            void GetIDList(out IntPtr idList);
            void SetIDList(IntPtr idList);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }

        [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPersistFile
        {
            void GetClassID(out Guid classId);
            [PreserveSig] int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string? fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string fileName);
        }
    }
}

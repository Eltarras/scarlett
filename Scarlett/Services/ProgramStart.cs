using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Starts a program the way Process.Start does through Windows' shell (the same flags, on a thread of its own), with
    /// the window that asks for it. A program that needs administrator rights makes Windows ask the player first, and Windows
    /// shows that prompt at once only when the asking window is in front. Microsoft asks for the window: without one the
    /// prompt may stay a blinking taskbar button, which Windows' full screen experience doesn't show. (In a Windows 11 VM,
    /// 30 December 2026, it came up in front without one too.) Process.Start passes a window only together with the shell's
    /// own error messages, which would come up behind the loading screen.
    /// The call returns once the player has answered, so it must not run on the UI thread: the loading screen would freeze.
    /// </summary>
    internal static class ProgramStart
    {
        /// <summary>The player said No to Windows' prompt, or it ran out unanswered.</summary>
        internal const int Cancelled = 1223; // ERROR_CANCELLED

        /// <returns>The process Windows started, null when it doesn't say (a file another running program opens).</returns>
        /// <exception cref="Win32Exception">Windows didn't start it (<see cref="Cancelled"/>: permission wasn't given).</exception>
        internal static Task<int?> RunAsync(ProcessStartInfo start, IntPtr owner)
        {
            var done = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try { done.SetResult(Run(start, owner)); }
                catch (Exception ex) { done.SetException(ex); }
            }) { IsBackground = true, Name = "Start a program" };
            thread.SetApartmentState(ApartmentState.STA); // the shell needs it, as Process.Start gives it
            thread.Start();
            return done.Task;
        }

        private static int? Run(ProcessStartInfo start, IntPtr owner)
        {
            var info = new ShellExecuteInfo
            {
                Size = Marshal.SizeOf<ShellExecuteInfo>(),
                Mask = NoCloseProcess | WaitForDde | NoErrorUi,
                Owner = owner,
                File = start.FileName,
                Parameters = start.Arguments.Length > 0 ? start.Arguments : null,
                Directory = start.WorkingDirectory.Length > 0 ? start.WorkingDirectory : null,
                Show = 1, // SW_SHOWNORMAL
            };
            if (!ShellExecuteEx(ref info)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (info.Process == IntPtr.Zero) return null;
            try { return GetProcessId(info.Process) is uint id and not 0 ? (int)id : null; }
            finally { CloseHandle(info.Process); }
        }

        private const uint NoCloseProcess = 0x40, WaitForDde = 0x100, NoErrorUi = 0x400;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShellExecuteInfo
        {
            public int Size;
            public uint Mask;
            public IntPtr Owner;
            public string? Verb;
            public string File;
            public string? Parameters;
            public string? Directory;
            public int Show;
            public IntPtr Instance;
            public IntPtr IdList;
            public string? Class;
            public IntPtr ClassKey;
            public uint HotKey;
            public IntPtr IconOrMonitor;
            public IntPtr Process;
        }

        [DllImport("shell32.dll", EntryPoint = "ShellExecuteExW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShellExecuteEx(ref ShellExecuteInfo info);
        [DllImport("kernel32.dll")] private static extern uint GetProcessId(IntPtr process);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}

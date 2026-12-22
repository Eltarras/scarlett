using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Scarlett.Services
{
    /// <summary>
    /// Reads and writes the small files that hold what the player made (settings, games added by hand, time played, picked
    /// art) so that a power cut or a kill in the middle of a save never costs them. A save goes to <c>&lt;file&gt;.tmp</c>,
    /// is flushed to the disk and then takes the file's place; the version before stays as <c>&lt;file&gt;.bak</c>. A read
    /// that finds the file damaged moves it to <c>&lt;file&gt;.damaged</c> and uses the .bak. Whatever deletes such a file
    /// to start over must delete its .bak too. No WinUI: linked into the tests.
    /// </summary>
    internal static class SafeFile
    {
        public const string BackupSuffix = ".bak", DamagedSuffix = ".damaged", TemporarySuffix = ".tmp";

        // Antivirus and backup programs hold a file for a moment; one second is longer than that takes.
        private const int Tries = 20, TryAgainMs = 50;

        // One file operation at a time. Taken before QueueGate, never the other way round.
        private static readonly object FileGate = new();

        // Files that are there but couldn't be read, with no backup to use instead: never written over in this run.
        private static readonly HashSet<string> Unread = new(StringComparer.OrdinalIgnoreCase);

        // Saves wait here and a pool thread writes them, so a caller on the UI thread never waits for the disk. Only the
        // newest text of a file is kept: holding a button on a row saves on every step.
        private static readonly object QueueGate = new();
        private static readonly Dictionary<string, string> Pending = new(StringComparer.OrdinalIgnoreCase);
        private static bool _draining;

        static SafeFile()
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
        }

        /// <summary>
        /// What the file holds, else what its backup holds, else null: there is no such file yet, or nothing of it can be
        /// used. <paramref name="parse"/> throws or gives null for text that isn't whole.
        /// </summary>
        public static T? Read<T>(string path, Func<string, T?> parse) where T : class
        {
            Flush();
            lock (FileGate)
            {
                Unread.Remove(path);
                var state = Load(path, parse, out var value);
                if (state == State.Good) return value;
                if (state == State.Damaged) SetAside(path);

                var backup = Load(path + BackupSuffix, parse, out value);
                if (backup == State.Good)
                {
                    DebugLogger.Log($"[Files] {Path.GetFileName(path)} is {state.ToString().ToLowerInvariant()}: using the version saved before it");
                    return value;
                }
                if (state == State.Locked || backup == State.Locked)
                {
                    Unread.Add(path);
                    DebugLogger.Log($"[Files] {Path.GetFileName(path)} can't be opened: left as it is, nothing is saved to it until Scarlett starts again");
                }
                return null;
            }
        }

        /// <summary>
        /// Saves <paramref name="text"/> as the file, very soon and off this thread. Written by the time
        /// <see cref="Flush"/> returns and when the process ends normally.
        /// </summary>
        public static void Write(string path, string text)
        {
            lock (QueueGate)
            {
                Pending[path] = text;
                if (_draining) return;
                _draining = true;
            }
            ThreadPool.UnsafeQueueUserWorkItem(_ => Flush(), null);
        }

        /// <summary>Writes everything saved so far before returning.</summary>
        public static void Flush()
        {
            lock (FileGate)
            {
                while (true)
                {
                    string path, text;
                    lock (QueueGate)
                    {
                        if (Pending.Count == 0) { _draining = false; return; }
                        (path, text) = Pending.First();
                        Pending.Remove(path);
                    }
                    try { WriteNow(path, text); }
                    catch (Exception ex) { DebugLogger.Log($"[Files] {Path.GetFileName(path)} not saved: {ex.Message}"); }
                }
            }
        }

        private static void WriteNow(string path, string text)
        {
            if (Unread.Contains(path)) throw new IOException("it couldn't be read, so it isn't written over");
            var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
            string temporary = path + TemporarySuffix;
            // Fails with the old file untouched (a full disk).
            Retry(() => WriteThrough(temporary, bytes));
            try
            {
                Retry(() =>
                {
                    if (File.Exists(path)) File.Replace(temporary, path, path + BackupSuffix, ignoreMetadataErrors: true);
                    else File.Move(temporary, path);
                });
                return;
            }
            catch (Exception ex) when (IsBusy(ex))
            {
                DebugLogger.Log($"[Files] {Path.GetFileName(path)} couldn't be swapped with its backup: {ex.Message}");
            }
            // The backup alone may be what is held: the new file can still take the old one's place whole.
            try { File.Move(temporary, path, overwrite: true); return; }
            catch (Exception ex) when (IsBusy(ex)) { }
            // Another program keeps the file open but lets it be written: write it in place, with a copy made first.
            try { WriteThrough(path + BackupSuffix, File.ReadAllBytes(path)); }
            catch (Exception ex) when (IsBusy(ex)) { DebugLogger.Log($"[Files] no backup of {Path.GetFileName(path)}: {ex.Message}"); }
            WriteThrough(path, bytes);
            DebugLogger.Log($"[Files] {Path.GetFileName(path)} written in place");
            try { File.Delete(temporary); } catch (Exception ex) when (IsBusy(ex)) { }
        }

        private static void WriteThrough(string path, byte[] bytes)
        {
            using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            file.Write(bytes);
            file.Flush(flushToDisk: true);
        }

        private enum State { Good, Missing, Damaged, Locked }

        private static State Load<T>(string path, Func<string, T?> parse, out T? value) where T : class
        {
            value = null;
            string text = "";
            try
            {
                Retry(() =>
                {
                    using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                    text = reader.ReadToEnd();
                });
            }
            catch (Exception ex) when (IsMissing(ex)) { return State.Missing; }
            catch (Exception ex) when (IsBusy(ex))
            {
                DebugLogger.Log($"[Files] can't open {Path.GetFileName(path)}: {ex.Message}");
                return State.Locked;
            }
            try { value = parse(text); }
            catch (Exception ex) { DebugLogger.Log($"[Files] {Path.GetFileName(path)} is damaged ({text.Length} characters): {ex.Message}"); }
            // Empty or full of zeros, as a power cut leaves a file, isn't JSON either.
            return value != null ? State.Good : State.Damaged;
        }

        private static void SetAside(string path)
        {
            try { Retry(() => File.Move(path, path + DamagedSuffix, overwrite: true)); }
            catch (Exception ex) when (IsBusy(ex)) { DebugLogger.Log($"[Files] can't set {Path.GetFileName(path)} aside: {ex.Message}"); }
        }

        private static void Retry(Action action)
        {
            for (int left = Tries; ; left--)
            {
                try { action(); return; }
                catch (Exception ex) when (left > 1 && IsBusy(ex) && !IsMissing(ex)) { Thread.Sleep(TryAgainMs); }
            }
        }

        private static bool IsMissing(Exception ex) => ex is FileNotFoundException or DirectoryNotFoundException;
        private static bool IsBusy(Exception ex) => ex is IOException or UnauthorizedAccessException;
    }
}

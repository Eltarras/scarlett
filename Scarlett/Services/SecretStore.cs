using System;
using System.Collections.Generic;
using Windows.Security.Credentials;

namespace Scarlett.Services
{
    /// <summary>
    /// API keys and other secrets, kept in the Windows Credential Locker (encrypted, per user and per app)
    /// instead of the plain-text settings file. Values are cached after the first read.
    /// </summary>
    public static class SecretStore
    {
        private const string Resource = "Scarlett";
        private static readonly Dictionary<string, string?> Cache = new();
        private static readonly object Gate = new();

        public static string? Get(string name)
        {
            lock (Gate)
            {
                if (Cache.TryGetValue(name, out var cached)) return cached;
                string? value = null;
                try
                {
                    var credential = new PasswordVault().Retrieve(Resource, name);
                    credential.RetrievePassword();
                    value = credential.Password;
                }
                catch (Exception ex) when (ex.HResult == unchecked((int)0x80070490)) { /* not stored */ }
                catch (Exception ex) { DebugLogger.Log($"[Secrets] read {name} failed: {ex.Message}"); }
                Cache[name] = value;
                return value;
            }
        }

        /// <summary>Stores the value, or removes it when empty. Returns false if the Credential Locker refused.</summary>
        public static bool Set(string name, string? value)
        {
            value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            lock (Gate)
            {
                try
                {
                    var vault = new PasswordVault();
                    string? before = null;
                    try
                    {
                        var stored = vault.Retrieve(Resource, name);
                        try { stored.RetrievePassword(); before = stored.Password; }
                        catch (Exception ex) { DebugLogger.Log($"[Secrets] {name} couldn't be read before it was replaced: {ex.Message}"); }
                        vault.Remove(stored);
                    }
                    catch (Exception ex) when (ex.HResult == unchecked((int)0x80070490)) { /* nothing stored yet */ }
                    try { if (value != null) vault.Add(new PasswordCredential(Resource, name, value)); }
                    catch when (!string.IsNullOrEmpty(before))
                    {
                        // The new one was refused with the old one already out: the old one goes back.
                        vault.Add(new PasswordCredential(Resource, name, before));
                        throw;
                    }
                }
                catch (Exception ex) { DebugLogger.Log($"[Secrets] write {name} failed: {ex.Message}"); return false; }
                Cache[name] = value;
                return true;
            }
        }
    }
}

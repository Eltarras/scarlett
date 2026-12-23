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
                    // Adding replaces the value stored under this name, so the old one stays when the new one is refused.
                    if (value != null) vault.Add(new PasswordCredential(Resource, name, value));
                    else
                    {
                        try { vault.Remove(vault.Retrieve(Resource, name)); }
                        catch (Exception ex) when (ex.HResult == unchecked((int)0x80070490)) { /* nothing stored */ }
                    }
                }
                catch (Exception ex) { DebugLogger.Log($"[Secrets] write {name} failed: {ex.Message}"); return false; }
                Cache[name] = value;
                return true;
            }
        }
    }
}

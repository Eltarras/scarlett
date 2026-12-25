using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces.Themes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The profiles of the people who share the device, from the name at the top of Home and Settings → Accounts: pick one
    /// to switch to it, add one, or edit them (name, Steam account, removing). What a profile has is
    /// <see cref="ProfileRules"/>'. A switch signs Steam in to the profile's account first, and changes nothing when that
    /// fails; then Scarlett starts again (<see cref="ProfileStore"/> says why). The pages open inside Settings while it is
    /// open, otherwise as panels of their own.
    /// </summary>
    internal sealed class ProfilePanels
    {
        private const string Ticked = "\uE73E", Person = "\uE77B";

        private readonly IShellHost _host;
        private readonly SettingsSurface _settings;

        /// <summary>The page a profile's name is typed on.</summary>
        private readonly TextEntry _textEntry;

        /// <summary>The name at the top of Home follows a rename of the profile in use.</summary>
        private readonly Action _nameChanged;

        public ProfilePanels(IShellHost host, SettingsSurface settings, TextEntry textEntry, Action nameChanged)
        {
            _host = host;
            _settings = settings;
            _textEntry = textEntry;
            _nameChanged = nameChanged;
        }

        private static ScarlettSettingsData Data => SettingsStore.Data;

        /// <summary>May more be added? On the Experimental channel only; those there already can be used and removed on Stable too.</summary>
        private static bool CanAdd => ExperimentalFeatures.IsOn(ExperimentalFeature.Profiles);

        private static string NameOf(PlayerProfile p) => ProfileRules.NameOf(Data, p, Environment.UserName);

        // ── The picker ─────────────────────────────────────────────────

        /// <summary>The picker: everyone, the one in use ticked, then adding and editing.</summary>
        public void Open()
        {
            if (ThemePreview.Holds(PreviewGate.SaveSetting)) return;
            var p = Page(L10n.Get("Profiles"), L10n.Get("ProfilesDescription"));
            Fill(0);
            Show(p, L10n.Get("Profiles"));

            void Fill(int focus) => p.List.SetRows(PickerRows(() => Fill(Math.Max(0, p.List.Index))), focus);
        }

        private List<PadRow> PickerRows(Action refill)
        {
            string active = ProfileRules.ActiveId(Data);
            var profiles = ProfileRules.All(Data);
            var rows = new List<PadRow>();
            // Before a second one is added there is only the person Scarlett always had.
            if (profiles.Count == 0)
                rows.Add(new() { Label = Data.ProfileName ?? Environment.UserName, Glyph = Ticked, Value = () => L10n.Get("InUse"), Fact = true });
            foreach (var profile in profiles)
            {
                bool inUse = profile.Id == active;
                rows.Add(new()
                {
                    Label = NameOf(profile),
                    Detail = SteamAccountName(profile.SteamAccount),
                    Glyph = inUse ? Ticked : Person,
                    Value = inUse ? () => L10n.Get("InUse") : null,
                    Invoke = () => { if (inUse) OpenOptions(profile.Id, refill); else AskToSwitch(profile.Id); },
                });
            }
            if (CanAdd)
                rows.Add(new() { Label = L10n.Get("AddProfile"), Detail = L10n.Get("AddProfileDescription"), Glyph = "\uE710", OpensPage = true, Invoke = () => Add(refill) });
            if (profiles.Count > 0)
                rows.Add(new() { Label = L10n.Get("EditProfiles"), Detail = L10n.Get("EditProfilesDescription"), Glyph = "\uE70F", OpensPage = true, Invoke = () => OpenEdit(refill) });
            return rows;
        }

        // ── Adding and editing ─────────────────────────────────────────

        /// <summary>A new profile: its Steam account first, when Steam knows any, whose name is then suggested for it.</summary>
        private void Add(Action added)
        {
            var accounts = SteamAccountSwitch.Accounts();
            if (accounts.Count == 0) { AskName(null); return; }
            PickSteamAccount(L10n.Get("AddProfile"), null, picked: false, AskName);

            void AskName(string? steamAccount)
            {
                string? suggested = accounts.FirstOrDefault(a => a.SteamId == steamAccount)?.Shown;
                _textEntry.Edit(L10n.Get("NewProfileName"), Environment.UserName, suggested, name =>
                {
                    if (Data.Profiles == null) LibraryService.KeepOwnTimes();
                    ProfileRules.Add(Data, ProfileRules.NewId(), name, steamAccount, SteamAccountSwitch.Current()?.SteamId);
                    Saved(added);
                    DebugLogger.Log($"[Profiles] added one: {ProfileRules.All(Data).Count} now");
                });
            }
        }

        private void OpenEdit(Action changed)
        {
            var p = Page(L10n.Get("EditProfiles"), L10n.Get("EditProfilesDescription"));
            Fill();
            Show(p, L10n.Get("EditProfiles"));

            void Fill()
            {
                int focus = Math.Max(0, p.List.Index);
                var rows = ProfileRules.All(Data).Select(profile => new PadRow
                {
                    Label = NameOf(profile),
                    Detail = SteamAccountName(profile.SteamAccount),
                    Glyph = Person,
                    OpensPage = true,
                    Invoke = () => OpenOptions(profile.Id, () => { Fill(); changed(); }),
                }).ToList();
                // The last one but the first removed: there are no profiles any more, only the person Scarlett always had.
                if (rows.Count == 0) rows.Add(new() { Label = Data.ProfileName ?? Environment.UserName, Glyph = Person, Fact = true });
                p.List.SetRows(rows, Math.Min(focus, rows.Count - 1));
            }
        }

        /// <summary>One profile: its name, its Steam account and removing it.</summary>
        private void OpenOptions(string id, Action changed)
        {
            if (ProfileRules.Find(Data, id) is not { } profile) return;
            var p = Page(L10n.Get("Profiles"), NameOf(profile));
            string? blocked = ProfileRules.CanRemove(Data, id) ? null
                : L10n.Get(id == ProfileRules.MainId ? "FirstProfileStays" : "SwitchProfileToRemove");
            void Changed() { p.List.RefreshValues(); changed(); }
            p.List.SetRows(new PadRow[]
            {
                new() { Label = L10n.Get("ProfileNameLabel"), Glyph = "\uE70F", OpensPage = true, Value = () => NameOf(profile),
                    Invoke = () => _textEntry.Edit(L10n.Get("ProfileNameLabel"), Environment.UserName,
                        id == ProfileRules.ActiveId(Data) ? Data.ProfileName : profile.Name, name =>
                        {
                            ProfileRules.Rename(Data, id, name);
                            Saved(Changed);
                        }) },
                new() { Label = L10n.Get("SteamAccount"), Glyph = Person, OpensPage = true, Value = () => SteamAccountName(profile.SteamAccount),
                    Detail = L10n.Get("ProfileSteamAccountDescription"),
                    Invoke = () => PickSteamAccount(NameOf(profile), profile.SteamAccount, picked: true, steam =>
                    {
                        ProfileRules.SetSteamAccount(Data, id, steam);
                        Saved(Changed);
                    }) },
                new() { Label = L10n.Get("RemoveProfile"), Glyph = "\uE74D", Detail = blocked, Enabled = blocked == null,
                    Invoke = () => AskToRemove(p, id, changed) },
            });
            Show(p, NameOf(profile));
        }

        /// <summary>The Steam accounts this PC remembers, and none. One not saved with Remember me can't be switched to, and says so.</summary>
        /// <param name="picked">Whether <paramref name="chosen"/> is a choice made before, to tick (null then: none).</param>
        private void PickSteamAccount(string who, string? chosen, bool picked, Action<string?> pick)
        {
            var p = Page(L10n.Get("SteamAccount"), who);
            void Pick(string? steam)
            {
                p.Back?.Invoke();
                pick(steam);
            }
            var rows = SteamAccountSwitch.Accounts().Select(account => new PadRow
            {
                Label = account.Shown,
                Detail = account.Remembered ? account.AccountName : L10n.Get("SteamAccountNotRemembered"),
                Glyph = picked && account.SteamId == chosen ? Ticked : Person,
                Enabled = account.Remembered,
                Invoke = () => Pick(account.SteamId),
            }).ToList();
            rows.Add(new()
            {
                Label = L10n.Get("ProfileSteamLeft"), Detail = L10n.Get("ProfileSteamLeftDescription"),
                Glyph = picked && chosen == null ? Ticked : "\uE711", Invoke = () => Pick(null),
            });
            int focus = rows.FindIndex(r => r.Glyph == Ticked);
            p.List.SetRows(rows, focus >= 0 ? focus : Math.Max(0, rows.FindIndex(r => r.Enabled)));
            Show(p, L10n.Get("SteamAccount"));
        }

        private void AskToRemove(PadPanel options, string id, Action changed)
        {
            if (ProfileRules.Find(Data, id) is not { } profile) return;
            string name = NameOf(profile);
            _host.Confirm(PanelSide.Full, L10n.Format("RemoveProfile0Question", name), L10n.Get("Remove"), () =>
            {
                if (!ProfileRules.Remove(Data, id)) return;
                Saved(changed);
                _ = ProfileStore.DeleteRemovedAsync();
                DebugLogger.Log($"[Profiles] removed one: {ProfileRules.All(Data).Count} now");
                if (_settings.Active != null) options.Back?.Invoke(); // outside Settings the question closed every page
                _host.ShowToast(L10n.Format("Profile0Removed", name));
            });
        }

        // ── Switching ──────────────────────────────────────────────────

        private bool _switching;

        private void AskToSwitch(string id)
        {
            if (_switching || _host.Launching || ProfileRules.Find(Data, id) is not { } profile) return;
            if (!FindAccount(profile, out var account)) return;
            string name = NameOf(profile);
            // Steam closes for a moment to change accounts, and a Steam game would end with it.
            if (account != null && SteamAccountSwitch.GameInTheWay() is { } inTheWay)
            {
                if (inTheWay.Game == null)
                {
                    _host.ShowToast(L10n.Format("Close0FirstToSwitchSteam", inTheWay.Name), NoticeKind.Error);
                    return;
                }
                _host.Confirm(PanelSide.Full, L10n.Format("Close0AndSwitchSteamTo1", inTheWay.Name, account.Shown), L10n.Get("CloseAndSwitch"), async () =>
                {
                    if (await SteamAccountSwitch.CloseAsync(inTheWay.Game)) await SwitchAsync(id, name, account);
                    else _host.ShowToast(L10n.Format("WindowsDidntLetScarlettClose0", inTheWay.Name), NoticeKind.Error);
                });
                return;
            }
            _host.ConfirmRestart(L10n.Format("SwitchToProfile0Question", name), L10n.Get("SwitchProfile"), () => _ = SwitchAsync(id, name, account));
        }

        /// <summary>
        /// The account Steam has to change to for <paramref name="profile"/>; null when it stays as it is. False, having
        /// said why, when Steam can't be switched to it.
        /// </summary>
        private bool FindAccount(PlayerProfile profile, out SteamAccount? account)
        {
            account = null;
            if (profile.SteamAccount is not string steam || SteamAccountSwitch.Current()?.SteamId == steam) return true;
            account = SteamAccountSwitch.Accounts().FirstOrDefault(a => a.SteamId == steam);
            if (account is { Remembered: true }) return true;
            _host.ShowToast(account == null ? L10n.Format("ProfileSteamForgotten0", NameOf(profile))
                : L10n.Format("SteamAccountNeedsRememberMe0", account.Shown), NoticeKind.Error);
            return false;
        }

        private async Task SwitchAsync(string id, string name, SteamAccount? account)
        {
            if (_switching) return;
            _switching = true;
            try
            {
                if (account != null)
                {
                    _host.ShowToast(L10n.Format("SigningInToSteamAs0", account.Shown), NoticeKind.Working);
                    await SteamAccountSwitch.SwitchAsync(account);
                }
                // Signing Steam in can take a while: Scarlett doesn't start again under a game that was started meanwhile.
                if (_host.Launching)
                {
                    _host.ShowToast(L10n.Get("ProfileKeptGameStarting"), NoticeKind.Error);
                    return;
                }
                if (!SettingsStore.SwitchProfile(id)) { _host.HideToast(); return; }
                DebugLogger.Log("[Profiles] switched; starting again");
                _host.ShowToast(L10n.Format("SwitchingToProfile0", name), NoticeKind.Working);
                App.RestartApp();
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Profiles] Steam wasn't switched, so the profile wasn't either: {ex.Message}");
                _host.ShowToast(ex is InvalidOperationException ? ex.Message : L10n.Format("CouldntSwitchSteam0", ex.Message), NoticeKind.Error);
                if (ex is SteamSignInNeededException) SteamAccountSwitch.ShowSteam();
            }
            finally { _switching = false; }
        }

        // ── Shared ─────────────────────────────────────────────────────

        private static string SteamAccountName(string? steamId) => steamId == null ? L10n.Get("ProfileSteamLeft")
            : SteamAccountSwitch.Accounts().FirstOrDefault(a => a.SteamId == steamId)?.Shown ?? L10n.Get("SteamAccountForgottenShort");

        private void Saved(Action changed)
        {
            SettingsStore.Save();
            _nameChanged();
            changed();
        }

        private PadPanel Page(string eyebrow, string title) => new(PanelSide.Full, eyebrow, title, settingsRows: _settings.Active != null);

        private void Show(PadPanel p, string name)
        {
            p.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
            _settings.OpenPage(p, name);
        }
    }
}

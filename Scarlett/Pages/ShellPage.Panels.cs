using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;

namespace Scarlett.Pages
{
    // Panels: game options (≡), System (View), Settings, add pickers, text entry, confirmations.
    public sealed partial class ShellPage
    {
        private readonly List<PadPanel> _panels = new();

        // ── Panel stack ─────────────────────────────────────────────────

        private void Push(PadPanel p, Grid? host = null)
        {
            p.Back ??= Pop;
            (host ?? PanelHost).Children.Add(p);
            _panels.Add(p);
            Scrim.Opacity = 1;
            Scrim.IsHitTestVisible = true;
            DispatcherQueue.TryEnqueue(p.Show); // after it's in the tree, so the slide-in animates
            UiSound.Play(ElementSoundKind.Show);
        }

        private void Pop()
        {
            if (_panels.Count == 0) return;
            var p = _panels[^1];
            _panels.RemoveAt(_panels.Count - 1);
            p.Hide();
            _ = RemoveLater(p);
            if (_panels.Count == 0)
            {
                Scrim.Opacity = 0;
                Scrim.IsHitTestVisible = false;
                if (_menuOpen) GameMenuOverlay.Focus(FocusState.Programmatic);
                else Focus(FocusState.Programmatic);
            }
            UiSound.Play(ElementSoundKind.Hide);
        }

        private async Task RemoveLater(PadPanel p)
        {
            await Task.Delay(300);
            if (p.Parent is Grid host) host.Children.Remove(p);
        }

        private void CloseAllPanels()
        {
            while (_panels.Count > 0) Pop();
        }

        private void PanelInput(PadButton b)
        {
            var top = _panels[^1];
            if (top.Handle(b)) return;
            if (b is PadButton.B or PadButton.Menu or PadButton.View) Pop();
        }

        private void Confirm(PanelSide side, string question, string yes, Action action)
        {
            bool inSettings = ActiveSettings != null;
            var p = new PadPanel(side, "Are you sure?", question, 360, settingsRows: inSettings);
            p.List.SetRows(new[]
            {
                new PadRow { Label = yes, Glyph = "", Invoke = () =>
                    {
                        if (inSettings) p.Back?.Invoke();
                        else CloseAllPanels();
                        action();
                    } },
                new PadRow { Label = "Cancel", Glyph = "", Invoke = () => p.Back?.Invoke() },
            }, inSettings ? 1 : 0);
            PushSettingsPage(p, "Confirm", question);
        }

        // ── ≡ Game options (game-specific only) ─────────────────────────


        private void OpenOptions()
        {
            object? focused = (object?)_launchGame ?? CurrentVersionItem ?? _product?.Cheapest?.Item ?? _tab switch
            {
                Tab.Home => HeroGame,
                Tab.Library => InDownloads ? FocusedJob?.Item : LibGrid.Current?.Tag is LibraryEntry le ? (object?)le.Primary ?? le.Owned.FirstOrDefault() : LibGrid.Current?.Tag,
                Tab.GamePass => GpShelves.Current is StoreItem gpi && !gpi.Id.StartsWith("gpall:") ? gpi : null,
                Tab.Store => StoreShelves.Current is StoreItem si && _storeGames.TryGetValue(si.Id, out var sg) ? sg.Cheapest?.Item : null,
                _ => null,
            };
            var rows = new List<PadRow>();
            string title;
            if (focused is Game g)
            {
                title = g.Name;
                rows.Add(new PadRow { Label = g.IsApp ? "Open" : "Play", Glyph = "", Invoke = () => { CloseAllPanels(); if (_launchGame == g) ConfirmLaunch(); else OpenLaunch(g); } });
                if (PowerService.Supported && !g.IsApp)
                    rows.Add(new PadRow
                    {
                        Label = PowerService.ScarlettControl ? "Power limits" : "Performance mode",
                        Detail = "On battery and plugged in, applied automatically while this game runs",
                        Glyph = "\uE945",
                        Value = () => PowerService.Summary(g),
                        Invoke = () => OpenGamePower(g),
                    });
                if (!g.IsApp) // apps get no game art
                    rows.Add(new PadRow { Label = "Change artwork", Detail = "Pick cover, tile, banner or logo", Glyph = "\uEB9F", Invoke = () => OpenArtMenu(g) });
                rows.Add(new PadRow
                {
                    Label = "Rename",
                    Detail = GameNames.IsRenamed(g) ? "Store name: " + (g.StoreName ?? g.Name) : "Choose the name Scarlett shows",
                    Glyph = "\uE8AC",
                    Invoke = () => OpenRename(g),
                });
                bool isHidden = LibraryService.IsHidden(g);
                rows.Add(new PadRow
                {
                    Label = isHidden ? "Show in library" : "Hide",
                    Detail = isHidden ? "Back on Home and in the Library" : "Hides it from Home and the Library. It stays under Library → Hidden.",
                    Glyph = isHidden ? "\uE7B3" : "\uED1A",
                    Invoke = () => SetHidden(g, !isHidden),
                });
                if (!g.IsApp && PlayStats.AchievementSummary(g) is string earned)
                    rows.Add(new PadRow { Label = "Achievements", Detail = earned + " unlocked", Glyph = "\uE734", Invoke = () => OpenAchievements(g) });
                if (!g.IsApp)
                    rows.Add(new PadRow { Label = "Refresh artwork", Detail = "Fetch art again (your picks are kept)", Glyph = "\uE91B", Invoke = () => { CloseAllPanels(); RefreshArt(g); } });
                if (g.InstallDir != null && Directory.Exists(g.InstallDir))
                    rows.Add(new PadRow { Label = "Show install folder", Detail = g.InstallDir, Glyph = "", Invoke = () => { CloseAllPanels(); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{g.InstallDir}\"") { UseShellExecute = true }); } });
                if (g.Source == GameSource.Manual)
                    rows.Add(new PadRow { Label = "Remove from library", Glyph = "", Invoke = () => Confirm(PanelSide.Right, $"Remove {g.Name}?", "Remove", () => { LibraryService.RemoveManual(g); ShowToast($"Removed {g.Name}"); }) });
                if (Uninstaller.CanUninstall(g))
                    rows.Add(new PadRow
                    {
                        Label = "Uninstall",
                        Detail = "Deletes the game from this device",
                        Glyph = "\uE74D",
                        Invoke = () => Confirm(PanelSide.Right, $"Uninstall {g.Name}?", "Uninstall", async () =>
                        {
                            CloseLaunch();
                            ShowToast($"Uninstalling {g.Name}…", spinner: true, ms: 120000);
                            try
                            {
                                await Uninstaller.UninstallAsync(g);
                                ShowToast($"{g.Name} was uninstalled");
                            }
                            catch (Exception ex)
                            {
                                DebugLogger.Log($"[Uninstall] {g.Key} failed: {ex}");
                                ShowToast($"Couldn't uninstall {g.Name}: {ex.Message}", ms: 5000);
                            }
                        }),
                    });
                rows.Add(PadRow.Section("Details"));
                rows.Add(new PadRow { Label = "Source", Value = () => g.SourceLabel, Enabled = true });
                rows.Add(new PadRow { Label = "Last played", Value = () => g.LastPlayed > 0 ? Ago(g.LastPlayed) : "never" });
                if (!g.IsApp) rows.Add(new PadRow { Label = "Time played", Value = () => PlayStats.Describe(g) ?? "none recorded" });
            }
            else if (focused is StoreItem s)
            {
                title = s.Title;
                var job = DownloadManager.Find(s);
                if (InstalledFor(s) is Game installed)
                    rows.Add(new PadRow { Label = "Play", Glyph = "\uE768", Invoke = () => { CloseAllPanels(); OpenLaunch(installed); } });
                else if (job is { Active: true })
                {
                    rows.Add(new PadRow { Label = "Status", Value = () => job.Status });
                    if (job.CanPause)
                        rows.Add(new PadRow
                        {
                            Label = job.State == DownloadState.Paused ? "Resume download" : "Pause download",
                            Glyph = job.State == DownloadState.Paused ? "\uE768" : "\uE769",
                            Invoke = () => { if (job.State == DownloadState.Paused) DownloadManager.Resume(job); else DownloadManager.Pause(job); CloseAllPanels(); },
                        });
                    rows.Add(new PadRow { Label = "Cancel download", Glyph = "\uE711", Invoke = () => Confirm(PanelSide.Right, $"Cancel downloading {s.Title}?", "Cancel download", () => DownloadManager.Cancel(job)) });
                }
                else
                    rows.Add(new PadRow { Label = "Download and install", Detail = "Installs here in Scarlett", Glyph = "\uE896", Invoke = () => { CloseAllPanels(); _ = GetStoreItemAsync(s); } });
                rows.Add(PadRow.Section("Details"));
                rows.Add(new PadRow { Label = "Store", Value = () => s.Source == GameSource.Xbox ? "Xbox / Game Pass" : s.Source.ToString() });
            }
            else return; // nothing selected (e.g. the "Full library" tile): ≡ is game-only

            var p = new PadPanel(PanelSide.Right, "Options", title);
            p.List.SetRows(rows);
            p.SetHints(("A", "Select"), ("B", "Close"));
            Push(p);
        }

        /// <summary>
        /// Rename a game (every installed copy of it). Kept across library refreshes. Store games keep their art, which is
        /// found by the store's name or ID; a game you added yourself looks for art under its new name.
        /// </summary>
        /// <summary>The game's achievements as its launcher has them: unlocked (newest first), then locked.</summary>
        private void OpenAchievements(Game g)
        {
            if (PlayStats.Achievements(g) is not { Count: > 0 } all) return;
            var rows = new List<PadRow>();
            var unlocked = all.Where(a => a.Unlocked).OrderByDescending(a => a.UnlockedAt ?? DateTimeOffset.MinValue).ToList();
            var locked = all.Where(a => !a.Unlocked).ToList();
            if (unlocked.Count > 0)
            {
                rows.Add(PadRow.Section($"Unlocked · {unlocked.Count}"));
                foreach (var a in unlocked)
                    rows.Add(new PadRow
                    {
                        Label = a.Name, Detail = a.Description.Length > 0 ? a.Description : null, Glyph = "\uE73E",
                        Value = a.UnlockedAt is DateTimeOffset at ? () => at.LocalDateTime.ToString("d MMM yyyy") : null,
                    });
            }
            if (locked.Count > 0)
            {
                rows.Add(PadRow.Section($"Locked · {locked.Count}"));
                foreach (var a in locked)
                    rows.Add(new PadRow
                    {
                        Label = a.Hidden ? "Hidden achievement" : a.Name,
                        Detail = a.Hidden ? "Revealed when you unlock it" : a.Description.Length > 0 ? a.Description : null,
                        Glyph = "\uE72E",
                    });
            }
            var p = new PadPanel(PanelSide.Right, "Achievements", $"{g.Name} · {unlocked.Count} of {all.Count}");
            p.List.SetRows(rows, 1);
            p.SetHints(("B", "Back"));
            Push(p);
        }

        private void OpenRename(Game g)
        {
            var copies = EntryFor(g).Games.ToList();
            if (!copies.Contains(g)) copies.Add(g);
            var storeName = g.StoreName ?? g.Name;
            var box = new TextBox
            {
                Text = g.Name,
                PlaceholderText = storeName,
                FontSize = 18,
                MaxLength = 120,
                Margin = new Thickness(0, 0, 0, 16),
                IsSpellCheckEnabled = false,
            };
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Windows.System.VirtualKey.Enter) return;
                e.Handled = true;
                SaveRename(copies, box.Text);
            };
            var p = new PadPanel(PanelSide.Right, "Rename", g.Name, 440) { Extra = box };
            var rows = new List<PadRow>
            {
                new PadRow { Label = "Type a name", Detail = "Tap the box to bring up the touch keyboard", Glyph = "\uE765", Invoke = () => { box.Focus(FocusState.Programmatic); box.SelectAll(); } },
                new PadRow { Label = "Save", Glyph = "\uE74E", Invoke = () => SaveRename(copies, box.Text) },
            };
            if (copies.Any(GameNames.IsRenamed))
                rows.Add(new PadRow { Label = "Reset to default", Detail = storeName, Glyph = "\uE777", Invoke = () => SaveRename(copies, null) });
            rows.Add(new PadRow { Label = "Cancel", Glyph = "\uE711", Invoke = () => p.Back?.Invoke() });
            p.List.SetRows(rows);
            p.SetHints(("A", "Select"), ("B", "Back"));
            Push(p);
        }

        /// <summary>Hide a game (every installed copy of it) or an app, or show it again.</summary>
        private void SetHidden(Game g, bool hidden)
        {
            var copies = g.IsApp ? new List<Game> { g } : EntryFor(g).Games.ToList();
            if (!copies.Contains(g)) copies.Add(g);
            if (hidden) CloseLaunch();
            CloseAllPanels();
            LibraryService.SetHidden(copies, hidden);
            _heroKey = null;
            _heroPath = null;
            Rebuild();
            ShowToast(hidden ? $"Hid {g.Name}. Find it under Library → Hidden." : $"{g.Name} is back in your library");
        }

        private void SaveRename(List<Game> copies, string? name)
        {
            name = name?.Trim();
            var before = copies[0].Name;
            LibraryService.Rename(copies, string.IsNullOrEmpty(name) ? null : name);
            foreach (var c in copies.Where(c => c.Source == GameSource.Manual)) ArtworkService.Forget(c); // its art follows its name
            CloseAllPanels();
            _heroKey = null;
            _heroPath = null;
            Rebuild();
            if (_pageOpen && _pageEntry != null && _pageEntry.Games.Intersect(copies).Any())
            {
                _pageEntry = EntryFor(copies[0]);
                GpTitle.Text = _pageEntry.Name;
            }
            var after = copies[0].Name;
            ShowToast(after == before ? "Name unchanged" : GameNames.IsRenamed(copies[0]) ? $"Renamed to {after}" : $"Back to {after}");
        }

        private void OpenArtMenu(Game g)
        {
            var p = new PadPanel(PanelSide.Right, "Change artwork", g.Name);
            p.List.SetRows(new[]
            {
                new PadRow { Label = "Cover", Detail = "Library grid", Glyph = "\uE8B9", Invoke = () => OpenArtPicker(g, ArtKind.Cover) },
                new PadRow { Label = "Tile", Detail = "Home \"Jump back in\" card", Glyph = "\uE8B9", Invoke = () => OpenArtPicker(g, ArtKind.Landscape) },
                new PadRow { Label = "Banner", Detail = "Home background", Glyph = "\uE8B9", Invoke = () => OpenArtPicker(g, ArtKind.Hero) },
                new PadRow { Label = "Logo", Detail = "Title on Home", Glyph = "\uE8B9", Invoke = () => OpenArtPicker(g, ArtKind.Logo) },
                new PadRow { Label = "Square tile", Detail = "Home row with Square tiles (SteamGridDB)", Glyph = "\uE8B9", Invoke = () => OpenArtPicker(g, ArtKind.Square) },
                new PadRow { Label = "Reset all to default", Glyph = "\uE777", Invoke = () => { ArtworkService.Reset(g); CloseAllPanels(); RefreshArt(g); } },
            });
            Push(p);
        }

        private void OpenArtPicker(Game g, ArtKind kind)
        {
            var name = kind switch { ArtKind.Cover => "cover", ArtKind.Landscape => "tile", ArtKind.Hero => "banner", ArtKind.Square => "square tile", _ => "logo" };
            var grid = new CoverGrid { Height = 470 };
            switch (kind)
            {
                case ArtKind.Cover: grid.SetColumns(6, 150, 232); break;
                case ArtKind.Landscape: grid.SetColumns(3, 330, 170); break;
                case ArtKind.Hero: grid.SetColumns(2, 500, 180); break;
                case ArtKind.Square: grid.SetColumns(4, 220, 220); break;
                default: grid.SetColumns(4, 240, 140); break;
            }
            grid.SetItems(Array.Empty<CoverItem>(), "Looking for artwork…");
            var p = new PadPanel(PanelSide.Full, "Choose a " + name, g.Name) { Extra = grid };
            p.List.Visibility = Visibility.Collapsed;
            p.ExtraInput = b => b != PadButton.B && grid.Handle(b);
            p.SetHints(("A", "Use this"), ("B", "Back"));
            grid.Activated += async item =>
            {
                if (item.Tag is not ArtChoice choice) return;
                ShowToast("Applying " + name + "…", spinner: true);
                var file = await ArtworkService.SetChoiceAsync(g, kind, choice.Url);
                CloseAllPanels();
                _heroKey = null;
                _heroPath = null;
                Rebuild();
                ShowToast(file != null ? "Artwork updated" : "Couldn't download that image");
            };
            Push(p);

            _ = ArtworkService.GetChoicesAsync(g, kind).ContinueWith(t => DispatcherQueue.TryEnqueue(() =>
            {
                var items = t.Result.Select((c, i) =>
                {
                    var item = new CoverItem { Title = c.Label, Tag = c, Badge = i == 0 ? "Default" : "" };
                    _ = ArtworkService.GetUrlAsync(c.ThumbUrl, "thumb_" + c.ThumbUrl.GetHashCode().ToString("X8"))
                        .ContinueWith(a => DispatcherQueue.TryEnqueue(() => item.SetArt(a.Result, kind == ArtKind.Cover ? 300 : 600)), TaskScheduler.Default);
                    return item;
                }).ToList();
                grid.SetItems(items, ArtworkService.ApiKey == null
                    ? "Add a SteamGridDB API key in Settings to see more artwork."
                    : "No artwork found for this game.");
            }), TaskScheduler.Default);
        }

        private bool _switchingControl;

        private async void TogglePowerControl()
        {
            if (_switchingControl) return;
            _switchingControl = true;
            bool toScarlett = !PowerService.ScarlettControl;
            ShowToast(toScarlett ? "Approve the admin prompt to turn off Armoury Crate's power control…" : "Approve the admin prompt to turn Armoury Crate back on…", spinner: true, ms: 60000);
            bool ok = await PowerService.SetScarlettControlAsync(toScarlett);
            ShowToast(ok ? (toScarlett ? "Scarlett now controls performance" : "Armoury Crate controls performance again") : "Not changed (the admin prompt was declined or failed)");
            _switchingControl = false;
            if (ActiveSettings is { } settings) settings.Refresh();
            else if (_panels.Count > 0) _panels[^1].List.RefreshValues();
        }

        private bool _armouryCrateAsked;

        /// <summary>
        /// When Scarlett comes to the front: if it controls performance but another app switched Armoury Crate back on,
        /// say so and offer to switch it off again. Asked once per session.
        /// </summary>
        private async Task CheckArmouryCrateAsync()
        {
            if (_armouryCrateAsked || _switchingControl || !PowerService.Supported || !PowerService.ScarlettControl
                || !SettingsStore.Data.OnboardingCompleted) return;
            string? reason = await Task.Run(ArmouryCrateServices.TakenBackReason);
            if (reason == null || _armouryCrateAsked || TourActive || _panels.Count > 0 || _menuOpen || _pageOpen) return;
            _armouryCrateAsked = true;
            DebugLogger.Log($"[Power] Armoury Crate is back on: {reason}");

            var p = new PadPanel(PanelSide.Right, "Performance", "Armoury Crate is back on", 480);
            p.List.SetRows(new[]
            {
                new PadRow { Label = "Another app turned Armoury Crate back on", Enabled = false,
                    Detail = "Scarlett controls performance, but Armoury Crate is running again. This often happens after uninstalling another handheld tool. While both run, they fight over power limits and the Command Center button can open Armoury Crate." },
                new PadRow { Label = "Turn Armoury Crate off again", Glyph = "\uE945",
                    Detail = "Recommended. Keeps your per-game watts. Windows asks for administrator approval.",
                    Invoke = () => { Pop(); RetakeArmouryCrate(); } },
                new PadRow { Label = "Let Armoury Crate control performance", Glyph = "\uE7E8",
                    Detail = "Scarlett switches to Armoury Crate's modes instead of its own watts.",
                    Invoke = () => { Pop(); TogglePowerControl(); } },
                new PadRow { Label = "Not now", Glyph = "\uE711", Detail = "Ask again the next time Scarlett starts.", Invoke = Pop },
            }, 1);
            p.SetHints(("A", "Select"), ("B", "Not now"));
            Push(p);
        }

        private async void RetakeArmouryCrate()
        {
            if (_switchingControl) return;
            _switchingControl = true;
            ShowToast("Approve the admin prompt to turn off Armoury Crate's power control…", spinner: true, ms: 60000);
            bool ok = await PowerService.RetakeControlAsync();
            ShowToast(ok ? "Armoury Crate is off again. Scarlett controls performance" : "Not changed (the admin prompt was declined or failed)");
            _switchingControl = false;
        }

        private PadRow DefaultPowerRow(PowerSource source) => new()
        {
            Label = (source == PowerSource.Battery ? "Default on battery" : "Default plugged in") + (PowerService.ScarlettControl ? "" : " (mode)"),
            Detail = PowerService.Supported ? "Outside games, and for games without their own limit" : "Not available on this device",
            Glyph = source == PowerSource.Battery ? "\uE859" : "\uE83E",
            Enabled = PowerService.Supported,
            Value = () => PowerService.Describe(PowerService.DefaultWatts(source)) + (PowerService.Source == source ? "  (now)" : ""),
            Adjust = dir => { PowerService.SetDefaultWatts(source, PowerService.Step(PowerService.DefaultWatts(source), dir)); UpdateHeroMeta(); },
        };

        /// <summary>A game's power limits: one for battery, one for plugged in. Left/right changes, A resets to default.</summary>
        private void OpenGamePower(Game g)
        {
            PadRow Row(PowerSource source) => new()
            {
                Label = source == PowerSource.Battery ? "On battery" : "Plugged in",
                Detail = PowerService.Source == source ? "Applies right now" : null,
                Glyph = source == PowerSource.Battery ? "\uE859" : "\uE83E",
                Value = () => PowerService.GameWatts(g, source) is int w && w >= 0
                    ? PowerService.Describe(w)
                    : "Default (" + PowerService.Describe(PowerService.DefaultWatts(source)) + ")",
                Adjust = dir => { PowerService.SetGameWatts(g, source, PowerService.StepGame(PowerService.GameWatts(g, source), dir)); UpdateHeroMeta(); },
                Invoke = () => { PowerService.SetGameWatts(g, source, -1); UpdateHeroMeta(); },
            };
            if (!PowerService.ScarlettControl)
            {
                // Armoury Crate ignores outside changes, so per-game limits only work with Scarlett's own control.
                var ac = new PadPanel(PanelSide.Right, "Performance", g.Name, 440);
                ac.List.SetRows(new[]
                {
                    new PadRow { Label = "Armoury Crate is controlling performance", Enabled = false,
                        Detail = "It can't be switched per game from outside: it ignores changes made by other apps." },
                    new PadRow { Label = "Use Scarlett performance control", Glyph = "\uE945",
                        Detail = "Per-game watts on battery and plugged in. Turns Armoury Crate's power control off.",
                        Invoke = () => { Pop(); TogglePowerControl(); } },
                    new PadRow { Label = "Power draw now", Enabled = false, Value = () => PowerService.SystemDrawWatts is double w ? $"{w:0.0} W" : "— (plugged in)" },
                }, 1);
                ac.SetHints(("A", "Select"), ("B", "Back"));
                Push(ac);
                return;
            }
            var p = new PadPanel(PanelSide.Right, "Power limits", g.Name, 440);
            p.List.SetRows(new[]
            {
                Row(PowerSource.Battery),
                Row(PowerSource.Plugged),
                PadRow.Section("How it works"),
                new PadRow { Label = "Scarlett sets these exact limits while the game runs (Armoury Crate's power control is off).", Enabled = false },
                new PadRow { Label = "Power draw now", Enabled = false, Value = () => PowerService.SystemDrawWatts is double w ? $"{w:0.0} W" : "— (plugged in)" },
            }, PowerService.Source == PowerSource.Battery ? 0 : 1);
            p.SetHints(("←", "→"), ("A", "Use default"), ("B", "Back"));
            Push(p);
        }

        private void RefreshArt(Game game)
        {
            ArtworkService.Forget(game);
            _heroKey = null;
            _heroPath = null;
            Rebuild();
            ShowToast("Refreshing artwork for " + game.Name);
        }

        // ── View: System panel (power + settings) ───────────────────────

        private void OpenSystem()
        {
            var (pct, charging) = BatteryState();
            var status = pct is int p ? $"{p}%{(charging ? " · charging" : "")}" : "Plugged in";
            var panel = new PadPanel(PanelSide.Left, ClockString(), status, 380);
            panel.List.SetRows(new[]
            {
                PadRow.Section("Power"),
                new PadRow { Label = "Sleep", Glyph = "", Invoke = () => { CloseAllPanels(); PowerActions.Sleep(); } },
                new PadRow { Label = "Restart", Glyph = "", Invoke = () => Confirm(PanelSide.Left, "Restart the device?", "Restart", PowerActions.Restart) },
                new PadRow { Label = "Shut down", Glyph = "", Invoke = () => Confirm(PanelSide.Left, "Shut down the device?", "Shut down", PowerActions.ShutDown) },
                new PadRow { Label = "Switch to desktop mode", Detail = "Leave Xbox mode and close Scarlett", Glyph = "", Invoke = () => Confirm(PanelSide.Left, "Switch to desktop mode?", "Switch to desktop", () => ExitToDesktopRequested?.Invoke(this, EventArgs.Empty)) },
                PadRow.Section("Performance"),
                DefaultPowerRow(PowerSource.Battery),
                DefaultPowerRow(PowerSource.Plugged),
                new PadRow
                {
                    Label = "Power draw now",
                    Detail = "Whole device, from the battery sensor (only while unplugged)",
                    Glyph = "\uE83E",
                    Enabled = false,
                    Value = () => PowerService.SystemDrawWatts is double w ? $"{w:0.0} W" : "—",
                },
                PadRow.Section("Scarlett"),
                new PadRow { Label = "Settings", Glyph = "", Invoke = OpenSettings },
            });
            panel.SetHints(("A", "Select"), ("B", "Close"));
            Push(panel);
        }

        private bool _epicSignedIn;

        private async void OpenEpicSignIn(Action? after)
        {
            var settings = ActiveSettings;
            var origin = settings?.ActivePage;
            ShowToast("Checking your Epic account…", spinner: true);
            try
            {
                if (await Legendary.IsSignedInAsync())
                {
                    _epicSignedIn = true;
                    ActiveSettings?.Refresh();
                    _ = LoadOwnedAsync(force: true);
                    ShowToast("Signed in to Epic Games");
                    after?.Invoke();
                    return;
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Epic] status check failed: {ex.GetType().Name}"); }

            Toast.Opacity = 0;
            if (settings != null && (settings != ActiveSettings || settings.ActivePage != origin)) return;

            bool launcher = Legendary.LauncherSignInFound;
            var panel = new PadPanel(PanelSide.Full, "Epic Games", "Sign in", settingsRows: settings != null);
            var pages = new List<PadPanel> { panel };
            panel.List.SetRows(new[]
            {
                new PadRow { Label = "Use the Epic Games Launcher (recommended)", Glyph = "\uE8AB",
                    Detail = launcher
                        ? "Easiest: takes over the launcher’s sign-in on this device, nothing to type. The launcher signs out."
                        : "Easiest: sign in to the Epic Games Launcher on this device first, then select this. The launcher signs out.",
                    Invoke = () => SignInEpicAsync(pages, settings, after, Legendary.TryImportLauncherLoginAsync,
                        "No Epic Games Launcher sign-in found. Sign in to the launcher first, or use Epic’s website.") },
                new PadRow { Label = "Sign in on Epic’s website", Glyph = "\uE774", OpensPage = true,
                    Detail = "Sign in with your Epic email and password on Epic’s page, inside Scarlett.",
                    Invoke = () => OpenEpicWebSignIn(pages, settings, after) },
                new PadRow { Label = "Sign in with a browser code", Glyph = "\uE8A7", OpensPage = true,
                    Detail = "For Google, Apple and other sign-ins Epic’s page won’t allow inside Scarlett.",
                    Invoke = () => OpenEpicCodeSignIn(pages, settings, after) },
                new PadRow { Label = "Cancel", Glyph = "\uE711", Invoke = () => panel.Back?.Invoke() },
            });
            PushSettingsPage(panel, "Epic Games sign-in", "Use the Epic Games Launcher’s sign-in, or sign in on Epic’s website.");
        }

        private bool _epicSigningIn;

        /// <summary>Runs one Epic sign-in method; on success closes the sign-in <paramref name="pages"/> that are still open.</summary>
        private async void SignInEpicAsync(List<PadPanel> pages, SettingsView? settings, Action? after, Func<Task<bool>> signIn, string failure, Action? failed = null)
        {
            if (_epicSigningIn) return;
            _epicSigningIn = true;
            try
            {
                ShowToast("Connecting Epic Games…", spinner: true, ms: 60000);
                _epicSignedIn = await signIn();
                if (!_epicSignedIn)
                {
                    ShowToast(failure, ms: 5000);
                    failed?.Invoke();
                    return;
                }
                for (int i = pages.Count - 1; i >= 0; i--)
                {
                    var page = pages[i];
                    bool onTop = settings != null ? ActiveSettings == settings && settings.ActivePage == page : _panels.Count > 0 && _panels[^1] == page;
                    if (onTop) page.Back?.Invoke();
                }
                ActiveSettings?.Refresh();
                _ = LoadOwnedAsync(force: true);
                ShowToast("Signed in to Epic Games. Syncing your library…");
                after?.Invoke();
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Epic] sign-in failed: {ex.GetType().Name}");
                ShowToast("Couldn't connect Epic Games. Try signing in again.");
                failed?.Invoke();
            }
            finally { _epicSigningIn = false; }
        }

        private void OpenEpicWebSignIn(List<PadPanel> pages, SettingsView? settings, Action? after)
        {
            var panel = new PadPanel(PanelSide.Full, "Epic Games", "Sign in on Epic’s website", settingsRows: settings != null);
            panel.List.Visibility = Visibility.Collapsed;
            pages.Add(panel);
            WebView2? web = null;
            web = AccountSignIn.EpicBrowser(code => SignInEpicAsync(pages, settings, after,
                () => Legendary.SignInWithCodeAsync(code), "Epic didn't accept the sign-in. Try again, or use the Epic Games Launcher.",
                failed: () => AccountSignIn.RestartEpicBrowser(web!)));
            panel.Extra = web;
            PushSettingsPage(panel, "Sign in on Epic’s website", wide: true);
        }

        private void OpenEpicCodeSignIn(List<PadPanel> pages, SettingsView? settings, Action? after)
        {
            var codeBox = new PasswordBox
            {
                PlaceholderText = "Epic authorization code",
                Margin = new Thickness(16, 0, 16, 16),
            };
            var panel = new PadPanel(PanelSide.Full, "Epic Games", "Sign in with a browser code", settingsRows: settings != null) { Extra = codeBox };
            pages.Add(panel);
            panel.List.SetRows(new[]
            {
                new PadRow { Label = "Open Epic sign-in", Glyph = "\uE8A7",
                    Detail = "Sign in in your browser and copy the authorizationCode value shown after you finish.",
                    Invoke = async () =>
                    {
                        if (!await Windows.System.Launcher.LaunchUriAsync(new Uri(Legendary.LoginUrl)))
                            ShowToast("Couldn't open the Epic sign-in page");
                    } },
                new PadRow { Label = "Paste code and sign in", Glyph = "\uE77B", Invoke = () => SignInEpicAsync(pages, settings, after, async () =>
                    {
                        var code = await AccountSignIn.ReadEpicCodeAsync(codeBox.Password);
                        codeBox.Password = "";
                        return await Legendary.SignInWithCodeAsync(code);
                    }, "Epic couldn't accept that code. Open Epic sign-in to get a new one.") },
                new PadRow { Label = "Back", Glyph = "\uE72B", Invoke = () => panel.Back?.Invoke() },
            });
            PushSettingsPage(panel, "Sign in with a browser code", "Sign in in your browser, then paste the one-time authorization code here.");
        }

        private static string KeyState(string? key) => SettingsStore.Clean(key) == null ? "Not set" : "Set ✓";

        private static string AppVersion
        {
            get
            {
                var v = Windows.ApplicationModel.Package.Current.Id.Version;
                return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
            }
        }

        private static bool StartupToXboxMode
        {
            get => Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\GamingConfiguration")?.GetValue("StartupToGamingHome") is int i && i != 0;
            set
            {
                using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\GamingConfiguration");
                k.SetValue("StartupToGamingHome", value ? 1 : 0, RegistryValueKind.DWord);
            }
        }

        // ── Text entry (API keys) ───────────────────────────────────────

        private void EditText(string title, string hint, string? current, Action<string?> save)
        {
            var box = new TextBox
            {
                Text = current ?? "",
                PlaceholderText = hint,
                FontSize = 18,
                Margin = new Thickness(16, 0, 16, 16),
                IsSpellCheckEnabled = false,
            };
            var p = new PadPanel(PanelSide.Full, "Enter", title, settingsRows: true);
            p.Extra = box;
            p.List.SetRows(new[]
            {
                new PadRow { Label = "Type with the keyboard", Detail = "Tap the box to bring up the touch keyboard", Glyph = "", Invoke = () => box.Focus(FocusState.Programmatic) },
                new PadRow { Label = "Paste from clipboard", Glyph = "", Invoke = async () =>
                    {
                        try
                        {
                            var data = Clipboard.GetContent();
                            if (data.Contains(StandardDataFormats.Text)) box.Text = (await data.GetTextAsync()).Trim();
                        }
                        catch (Exception ex) { DebugLogger.Log($"[Settings] paste failed: {ex.Message}"); }
                    } },
                new PadRow { Label = "Save", Glyph = "\uE74E", Invoke = () =>
                    {
                        save(SettingsStore.Clean(box.Text));
                        p.Back?.Invoke();
                        ShowToast("Saved");
                    } },
                new PadRow { Label = "Clear", Glyph = "", Invoke = () => box.Text = "" },
                new PadRow { Label = "Cancel", Glyph = "", Invoke = () => p.Back?.Invoke() },
            });
            PushSettingsPage(p, title, hint);
        }

        // ── Add a game / app ────────────────────────────────────────────

        private void OpenAddPicker(bool isApp)
        {
            string title = isApp ? "Add an app" : "Add a game";
            bool inSettings = ActiveSettings != null;
            var p = new PadPanel(PanelSide.Full, title, "Choose a program", settingsRows: inSettings);
            var browse = new PadRow { Label = "Browse for a program…", Detail = "Opens File Explorer to pick a program or shortcut",
                Glyph = "", Invoke = () => PickProgramFile(isApp) };
            p.List.SetRows(new[]
            {
                browse,
                PadRow.Section("Installed programs"),
                new PadRow { Label = "Looking for installed programs…", Enabled = false },
            });
            PushSettingsPage(p, title);

            _ = Task.Run(ManualLibrary.FindInstalledPrograms).ContinueWith(t => DispatcherQueue.TryEnqueue(() =>
            {
                var already = ManualLibrary.Entries.Select(e => e.LaunchTarget).ToHashSet(StringComparer.OrdinalIgnoreCase);
                // A Steam shortcut to a Steam game that's installed is already in the library as that game.
                foreach (var g in LibraryService.Games.Where(g => g.Source == GameSource.Steam))
                    already.Add("steam://rungameid/" + g.SourceId);
                var rows = new List<PadRow>
                {
                    browse,
                    PadRow.Section($"Installed programs ({t.Result.Count})"),
                };
                foreach (var prog in t.Result)
                {
                    bool added = already.Contains(prog.Target);
                    bool steamShortcut = prog.Group == ManualLibrary.SteamShortcutGroup;
                    rows.Add(new PadRow
                    {
                        Label = prog.Name,
                        Detail = added ? "Already in your library" : steamShortcut ? "Steam shortcut · starts through Steam, with your Steam Input setup" : prog.Group,
                        PreviewDetail = $"{prog.Group}\n{prog.Target}",
                        Glyph = prog.Kind == LaunchKind.Aumid ? "" : "",
                        Enabled = !added,
                        Invoke = () => AddProgram(prog.Name, prog.Kind, prog.Target, isApp),
                    });
                }
                p.List.SetRows(rows, focus: inSettings ? 0 : 2);
            }), TaskScheduler.Default);
        }

        /// <summary>Pick a program or shortcut with File Explorer's picker (the folder browser is the fallback).</summary>
        private async void PickProgramFile(bool isApp)
        {
            try
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker
                {
                    SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder,
                    ViewMode = Windows.Storage.Pickers.PickerViewMode.List,
                    CommitButtonText = isApp ? "Add app" : "Add game",
                };
                foreach (var type in new[] { ".exe", ".lnk", ".url", ".bat", ".cmd" }) picker.FileTypeFilter.Add(type);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainHwnd);
                var file = await picker.PickSingleFileAsync();
                if (file == null) return; // cancelled
                var path = file.Path;
                var ext = Path.GetExtension(path).ToLowerInvariant();
                string name = Path.GetFileNameWithoutExtension(path);
                if (ext == ".exe")
                {
                    var product = FileVersionInfo.GetVersionInfo(path).ProductName;
                    if (!string.IsNullOrWhiteSpace(product)) name = product.Trim();
                }
                if (ext == ".url" && ManualLibrary.SteamUrl(path) is string steam)
                    AddProgram(name, LaunchKind.Uri, steam, isApp);
                else
                    AddProgram(name, LaunchKind.Exe, path, isApp);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Manual] file picker failed: {ex.Message}");
                OpenFileBrowser(isApp, null);
            }
        }

        private void AddProgram(string name, LaunchKind kind, string target, bool isApp)
        {
            LibraryService.AddManual(name, kind, target, isApp);
            CloseAllPanels();
            // Show it where it landed.
            _libRailIndex = isApp ? _libRail.Count - 1 : 0;
            ShowTab(Tab.Library);
            BuildLibrary();
            ShowToast($"Added {name} to {(isApp ? "Apps" : "Games")}");
        }

        /// <summary>Controller-friendly folder browser: drives → folders → .exe files.</summary>
        private void OpenFileBrowser(bool isApp, string? folder)
        {
            bool inSettings = ActiveSettings != null;
            var rows = new List<PadRow>();
            if (folder == null)
            {
                foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
                    rows.Add(new PadRow { Label = drive.Name.TrimEnd('\\'), Detail = drive.VolumeLabel,
                        PreviewDetail = drive.RootDirectory.FullName, OpensPage = inSettings,
                        Glyph = "", Invoke = () => OpenFileBrowser(isApp, drive.RootDirectory.FullName) });
            }
            else
            {
                try
                {
                    foreach (var dir in Directory.EnumerateDirectories(folder).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        var attrs = File.GetAttributes(dir);
                        if ((attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        var path = dir;
                        rows.Add(new PadRow { Label = Path.GetFileName(dir), PreviewDetail = path, OpensPage = inSettings,
                            Glyph = "", Invoke = () => OpenFileBrowser(isApp, path) });
                    }
                    foreach (var exe in Directory.EnumerateFiles(folder, "*.exe").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        var path = exe;
                        var product = FileVersionInfo.GetVersionInfo(exe).ProductName;
                        var name = string.IsNullOrWhiteSpace(product) ? Path.GetFileNameWithoutExtension(exe) : product.Trim();
                        rows.Add(new PadRow { Label = Path.GetFileName(exe), Detail = "Add as \"" + name + "\"",
                            PreviewDetail = $"Add as \"{name}\"\n{path}", Glyph = "", Invoke = () => AddProgram(name, LaunchKind.Exe, path, isApp) });
                    }
                }
                catch (Exception ex)
                {
                    rows.Add(new PadRow { Label = "Can't open this folder", Detail = ex.Message, Enabled = false });
                }
                if (rows.Count == 0) rows.Add(new PadRow { Label = "Nothing to add here", Enabled = false });
            }
            var p = new PadPanel(PanelSide.Full, isApp ? "Add an app · browse" : "Add a game · browse", folder ?? "This device", settingsRows: inSettings);
            p.List.SetRows(rows);
            p.SetHints(("A", "Open / add"), ("B", "Up"));
            string location = folder == null ? "Browse" : Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
            if (string.IsNullOrEmpty(location)) location = folder!;
            PushSettingsPage(p, location, folder);
        }
    }
}

using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class EaInstallsTests
    {
        // Made up in the shape of the EA app's files; no game's own file is copied here.
        private const string Newer = """
            <?xml version="1.0" encoding="utf-8"?>
            <DiPManifest version="4.0">
              <buildMetaData><featureFlags forceTouchupInstallerAfterUpdate="0" /></buildMetaData>
              <contentIDs><contentID>1026480</contentID><contentID>Origin.OFR.50.0001452</contentID><contentID>1026480</contentID></contentIDs>
              <gameTitles>
                <gameTitle locale="de_DE">Ein Spiel</gameTitle>
                <gameTitle locale="en_GB">A Game (UK)</gameTitle>
                <gameTitle locale="en_US">A Game™</gameTitle>
              </gameTitles>
              <runtime>
                <launcher uid="1"><name locale="en_US">A Game</name><filePath>[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\A Game\Install Dir]bin/AGame.exe</filePath><trial>0</trial></launcher>
                <launcher uid="2"><filePath>[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\A Game\Install Dir]AGameTrial.exe</filePath><trial>1</trial></launcher>
              </runtime>
            </DiPManifest>
            """;

        private const string Older = """
            <?xml version="1.0" encoding="utf-16"?>
            <game manifestVersion="1.1">
              <metadata>
                <localeInfo locale="fr_FR"><title>Un jeu</title></localeInfo>
                <localeInfo locale="en_US"><title>An Older Game</title></localeInfo>
              </metadata>
              <contentIDs><contentID>70619</contentID></contentIDs>
            </game>
            """;

        private static EaInstalls.Description Read(string xml, Encoding? encoding = null)
        {
            encoding ??= new UTF8Encoding(false);
            return EaInstalls.Read(encoding.GetPreamble().Concat(encoding.GetBytes(xml)).ToArray());
        }

        [Fact]
        public void ReadsTheIdsTheEnglishTitleAndThePrograms()
        {
            var game = Read(Newer);
            Assert.Equal(new[] { "1026480", "Origin.OFR.50.0001452" }, game.Ids);
            Assert.Equal("A Game™", game.Title);
            Assert.Equal(new[] { @"bin\AGame.exe", "AGameTrial.exe" }, game.Programs);
        }

        [Fact]
        public void ReadsTheOlderFormInUtf16()
        {
            var game = Read(Older, Encoding.Unicode);
            Assert.Equal(new[] { "70619" }, game.Ids);
            Assert.Equal("An Older Game", game.Title);
            Assert.Empty(game.Programs);
        }

        [Fact]
        public void AFileThatNamesTheWrongEncodingIsStillRead() => Assert.Equal("An Older Game", Read(Older).Title);

        [Fact]
        public void WithoutAnEnglishTitleAnotherLanguageNamesIt() =>
            Assert.Equal("Ein Spiel", Read("<DiPManifest><gameTitles><gameTitle locale=\"de_DE\">Ein Spiel</gameTitle></gameTitles></DiPManifest>").Title);

        [Theory]
        [InlineData("")]
        [InlineData("not xml")]
        [InlineData("<DiPManifest><contentIDs><contentID>1")]
        [InlineData("<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><DiPManifest><contentIDs><contentID>&e;</contentID></contentIDs></DiPManifest>")]
        public void ADamagedFileIsRefused(string xml) => Assert.ThrowsAny<XmlException>(() => Read(xml));

        [Fact]
        public void OnlyIdsThatFitALinkCount() =>
            Assert.Equal(new[] { "ok-1" }, Read("<g><contentID>a&amp;b=c</contentID><contentID> </contentID><contentID>../x</contentID><contentID> ok-1 </contentID></g>").Ids);

        [Fact]
        public void ProgramsOutsideTheGamesFolderDontCount() =>
            Assert.Empty(Read(@"<g><launcher><filePath>[X]..\..\Windows\notepad.exe</filePath></launcher><launcher><filePath>C:\Windows\notepad.exe</filePath></launcher><launcher><filePath>[X]</filePath></launcher></g>").Programs);

        // ── What is listed ──────────────────────────────────────────────────

        [Fact]
        public void ListsAGameWhoseProgramIsThere()
        {
            var install = EaInstalls.Resolve(@"C:\Program Files\EA Games\A Game", "Entry's name", Read(Newer),
                file => file == @"C:\Program Files\EA Games\A Game\bin\AGame.exe", out _);
            Assert.Equal(new EaInstalls.Install("1026480", "A Game™", @"C:\Program Files\EA Games\A Game"), install);
        }

        [Fact]
        public void AGameWithoutATitleTakesTheEntrysNameThenTheFolders()
        {
            var untitled = new EaInstalls.Description(new[] { "1" }, null, Array.Empty<string>());
            Assert.Equal("Entry", EaInstalls.Resolve(@"D:\EA\X", "Entry ", untitled, _ => true, out _)!.Name);
            Assert.Equal("X", EaInstalls.Resolve(@"D:\EA\X", null, untitled, _ => true, out _)!.Name);
        }

        [Fact]
        public void WhatCantBeStartedIsLeftOutWithTheReason()
        {
            Assert.Null(EaInstalls.Resolve(@"D:\X", null, null, _ => true, out string? missing));
            Assert.Equal("no description in its folder", missing);
            Assert.Null(EaInstalls.Resolve(@"D:\X", null, new EaInstalls.Description(Array.Empty<string>(), "X", Array.Empty<string>()), _ => true, out string? noId));
            Assert.Equal("no content ID in its description", noId);
            Assert.Null(EaInstalls.Resolve(@"D:\X", null, Read(Newer), _ => false, out string? unfinished));
            Assert.Equal("none of its programs is there", unfinished);
        }

        [Fact]
        public void FindsTheFoldersInWindowsInstalledAppsAndTheUsualPlace()
        {
            var apps = new WindowsApp[]
            {
                new("{A}", "A Game", @"C:\Program Files\EA Games\A Game\", "\"C:\\Program Files\\Common Files\\EAInstaller\\A Game\\Cleanup.exe\" uninstall_game -autologging"),
                new("{B}", "Another program", @"C:\Program Files\Other", "\"C:\\Program Files\\Other\\Cleanup.exe\" uninstall_game"),
                new("{C}", "No folder", null, @"C:\X\EAInstaller\C\Cleanup.exe uninstall_game"),
                new("{D}", "No command", @"C:\Program Files\D", null),
            };
            var folders = EaInstalls.Folders(apps, new[] { @"c:\program files\ea games\a game", @"C:\Program Files\EA Games\B" });
            Assert.Equal(new (string, string?)[] { (@"C:\Program Files\EA Games\A Game", "A Game"), (@"C:\Program Files\EA Games\B", null) }, folders);
        }

        // ── Links ───────────────────────────────────────────────────────────

        [Fact]
        public void StartsThroughTheEaApp() => Assert.Equal("origin2://game/launch/?offerIds=1026480", EaInstalls.LaunchLink("1026480"));

        [Theory]
        [InlineData("origin2://game/launch/?offerIds=1026480", "1026480")]
        [InlineData("origin2://game/launch?offerIds=1,2%2C3&autoDownload=1", "1 2 3")]
        [InlineData("link2ea://launchgame/1026480?platform=steam&theme=x", "1026480")]
        [InlineData("origin2://library/open", "")]
        [InlineData("origin2://game/launch/", "")]
        [InlineData("steam://rungameid/1026480", "")]
        public void KnowsTheGamesALinkStarts(string link, string ids) => Assert.Equal(ids, string.Join(' ', EaInstalls.IdsFromLink(link)));

        [Fact]
        public void ALinkAddedByHandIsThatGame()
        {
            var game = new Game { Key = "ea:1026480", Source = GameSource.Ea, SourceId = "1026480", InstallDir = @"C:\EA\A" };
            var own = new OwnTitle("manual:a", Array.Empty<string>(), new[] { "origin2://game/launch/?offerIds=5,1026480" }, "");
            Assert.Same(game, LauncherGames.AddedByHand(new[] { game }, new[] { own })["manual:a"]);
        }

        [Fact]
        public void SteamsCopyOfAnEaGameIsSteams()
        {
            var steam = new Game { Key = "steam:1", Source = GameSource.Steam, InstallDir = @"C:\Steam\steamapps\common\A Game" };
            var ea = new Game { Key = "ea:1026480", Source = GameSource.Ea, InstallDir = @"C:\Steam\steamapps\common\A Game" };
            Assert.Same(steam, Assert.Single(LauncherGames.WithoutDoubles(new[] { steam, ea })));
        }
    }
}

using Scarlett.Services;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What a screen's EDID says of VRR, and which of the driver's screens it is (VrrScreen).</summary>
    public class VrrScreenTests
    {
        /// <summary>An EDID with its maker, its own resolution, the range descriptor and AMD's block, each left out when null.</summary>
        private static byte[] Edid(int w = 1920, int h = 1200, byte[]? range = null, byte[]? amd = null, byte serial = 1)
        {
            var e = new byte[amd == null ? 128 : 256];
            for (int i = 1; i <= 6; i++) e[i] = 0xFF;
            (e[8], e[9]) = (0x4C, 0x83); // SDC
            e[12] = serial;
            (e[54], e[55]) = (0x10, 0x27);
            (e[56], e[58]) = ((byte)w, (byte)(w >> 8 << 4));
            (e[59], e[61]) = ((byte)h, (byte)(h >> 8 << 4));
            if (range != null)
            {
                e[75] = 0xFD; // the second descriptor, at 72
                range.CopyTo(e, 76);
            }
            if (amd != null)
            {
                e[128] = 0x02;
                byte[] other = { 0x23, 0x09, 0x07, 0x07 }; // an audio block first
                other.CopyTo(e, 132);
                e[136] = (byte)(3 << 5 | amd.Length);
                amd.CopyTo(e, 137);
                e[130] = (byte)(4 + other.Length + 1 + amd.Length);
            }
            return e;
        }

        private static string Hex(byte[] edid) => Convert.ToHexString(edid);

        [Fact]
        public void ReadsTheLegionGo2sPanel()
        {
            var range = new byte[] { 0x00, 0x1E, 0x90, 0xBE, 0xBE, 0x27, 0x01 };
            Assert.Equal((30, 144), VrrScreen.Range(Edid(range: range)));
            Assert.Equal((30, 144), VrrScreen.Range(Edid(range: range, amd: new byte[] { 0x1A, 0, 0, 0x03, 0x0B, 0x1E, 0x90 })));
        }

        [Fact]
        public void AmdsBlockComesBeforeTheGeneralRange()
        {
            // A monitor that takes 48–120 Hz over this connection, with FreeSync up to 100 Hz.
            var edid = Edid(range: new byte[] { 0x00, 48, 120 }, amd: new byte[] { 0x1A, 0, 0, 0x01, 0x01, 0x30, 0x64, 0xE6 });
            Assert.Equal((48, 100), VrrScreen.Range(edid));
        }

        [Fact]
        public void ARangeAbove255HzIsRead()
        {
            Assert.Equal((48, 360), VrrScreen.Range(Edid(range: new byte[] { 0x02, 48, 105 })));
            Assert.Equal((48, 360), VrrScreen.Range(Edid(range: new byte[] { 0x02, 48, 105 }, amd: new byte[] { 0x1A, 0, 0, 3, 1, 48, 255 })));
            Assert.Equal((265, 300), VrrScreen.Range(Edid(range: new byte[] { 0x03, 10, 45 })));
        }

        [Fact]
        public void NoRangeWhenTheScreenDoesNotSay()
        {
            Assert.Null(VrrScreen.Range(null));
            Assert.Null(VrrScreen.Range(Array.Empty<byte>()));
            Assert.Null(VrrScreen.Range(new byte[128]));
            Assert.Null(VrrScreen.Range(Edid()));
            // A range that can't be one.
            Assert.Null(VrrScreen.Range(Edid(range: new byte[] { 0x00, 144, 30 })));
            Assert.Null(VrrScreen.Range(Edid(range: new byte[] { 0x00, 0, 0 })));
            // Another maker's block, and one that runs past its extension.
            Assert.Null(VrrScreen.Range(Edid(amd: new byte[] { 0x03, 0x0C, 0, 0x10, 0, 48, 100 })));
            var broken = Edid(amd: new byte[] { 0x1A, 0, 0, 1, 1, 48, 100 });
            broken[136] |= 0x1F;
            Assert.Null(VrrScreen.Range(broken));
            broken[130] = 0xFF;
            Assert.Null(Record.Exception(() => VrrScreen.Range(broken)));
            Assert.Null(Record.Exception(() => VrrScreen.Range(broken.Take(200).ToArray())));
        }

        [Fact]
        public void TheOnlyScreenIsTheMainOne()
        {
            Assert.Equal(0, VrrScreen.Match(null, 1, new[] { new DriverScreen(0, 0, 0, null) }));
            Assert.Equal(-1, VrrScreen.Match(Edid(), 1, Array.Empty<DriverScreen>()));
            // Windows uses another one too, perhaps on other graphics: the driver's only one may not be the main one.
            Assert.Equal(-1, VrrScreen.Match(null, 2, new[] { new DriverScreen(0, 0, 0, null) }));
            Assert.Equal(-1, VrrScreen.Match(Edid(), 2, new[] { new DriverScreen(0x1234, 1920, 1080, null) }));
        }

        [Fact]
        public void AScreenIsToldApartByItsEdid()
        {
            var main = Edid(serial: 2);
            var screens = new[]
            {
                new DriverScreen(0x834C, 1920, 1200, Hex(Edid(serial: 1))),
                new DriverScreen(0x834C, 1920, 1200, string.Join(" ", main.Select(b => b.ToString("x2")))),
            };
            Assert.Equal(1, VrrScreen.Match(main, 2, screens));
            Assert.Equal(-1, VrrScreen.Match(main, 2, new[] { screens[1], screens[1] }));
        }

        [Fact]
        public void WithoutItsEdidByMakerAndResolution()
        {
            var panel = new DriverScreen(0x834C, 1920, 1200, "");
            var monitor = new DriverScreen(0xE305, 3440, 1440, null);
            Assert.Equal(1, VrrScreen.Match(Edid(), 2, new[] { monitor, panel }));
            Assert.Equal(1, VrrScreen.Match(Edid(), 2, new[] { monitor, panel with { Maker = 0x4C83 } })); // the other byte order
            Assert.Equal(-1, VrrScreen.Match(Edid(), 2, new[] { monitor, panel with { Width = 2560, Height = 1600 } }));
            Assert.Equal(-1, VrrScreen.Match(Edid(), 3, new[] { panel, monitor, panel })); // two alike: not certain
        }
    }
}

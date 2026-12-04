using Microsoft.Win32;
using System;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>A handheld recognized for setup and standard Windows gamepad input.</summary>
    internal sealed record ExperimentalHandheld(string Id, string Name, params string[] FirmwareIds)
    {
        // Windows model and board IDs reference Handheld Companion's device selector:
        // https://github.com/Valkirie/HandheldCompanion/blob/ed6bc5153f6f316f9545ec176e739e61e359244b/HandheldCompanion/Devices/IDevice.cs
        private static readonly ExperimentalHandheld[] Legion =
        {
            new("legion-go", "Lenovo Legion Go", "83E1"),
            new("legion-go-2", "Lenovo Legion Go 2", "83N0", "83N1"),
            new("legion-go-s", "Lenovo Legion Go S", "83L3", "83N6", "83Q2", "83Q3"),
        };

        private static readonly ExperimentalHandheld[] Claw =
        {
            new("msi-claw-a1m", "MSI Claw A1M", "MS-1T41"),
            new("msi-claw-7-ai-plus", "MSI Claw 7 AI+", "MS-1T42"),
            new("msi-claw-8-ai-plus", "MSI Claw 8 AI+", "MS-1T52"),
            new("msi-claw-a8", "MSI Claw A8", "MS-1T8K"),
            new("msi-claw-8-ex-ai-plus", "MSI Claw 8 EX AI+", "MS-1T91"),
        };

        // Additional system product aliases reference Handheld Daemon's ONEXPLAYER device list:
        // https://github.com/hhd-dev/hhd/blob/144dd638dc50aa214939fe17c1983895556e0468/src/hhd/device/oxp/const.py
        private static readonly ExperimentalHandheld[] OneXPlayer =
        {
            new("onexplayer-x1-intel", "ONEXPLAYER X1 (Intel)", "ONEXPLAYER X1 i"),
            new("onexplayer-x1-amd", "ONEXPLAYER X1 (AMD)", "ONEXPLAYER X1 A", "ONEXPLAYER X1z"),
            new("onexplayer-x1-mini", "ONEXPLAYER X1 Mini", "ONEXPLAYER X1 mini"),
            new("onexplayer-x1-mini-pro", "ONEXPLAYER X1 Mini Pro", "ONEXPLAYER X1Mini Pro"),
            new("onexplayer-x1-pro", "ONEXPLAYER X1 Pro", "ONEXPLAYER X1Pro", "ONEXPLAYER X1Pro EVA-02"),
            new("onexplayer-x1-air", "ONEXPLAYER X1 Air", "ONEXPLAYER X1Air"),
            new("onexplayer-x2", "ONEXPLAYER X2", "ONEXPLAYER X2"),
            new("onexplayer-x2-mini-pro", "ONEXPLAYER X2 Mini Pro", "ONEXPLAYER X2Mini PRO"),
            new("onexplayer-g1", "ONEXPLAYER G1", "ONEXPLAYER G1 i", "ONEXPLAYER G1 A"),
            new("onexfly", "ONEXPLAYER OneXFly", "ONEXPLAYER F1", "ONEXPLAYER F1 EVA-01", "ONEXPLAYER F1L", "ONEXPLAYER F1 OLED"),
            new("onexfly-pro", "ONEXPLAYER OneXFly F1 Pro", "ONEXPLAYER F1Pro", "ONEXPLAYER F1 EVA-02"),
            new("onexplayer-mini", "ONEXPLAYER Mini series", "ONEXPLAYER mini A07", "ONEXPLAYER Mini Pro"),
            new("onexplayer-2", "ONEXPLAYER 2", "ONEXPLAYER 2", "ONEXPLAYER 2 ARP23", "ONEXPLAYER 2 GA18"),
            new("onexplayer-2-pro", "ONEXPLAYER 2 Pro", "ONEXPLAYER 2 PRO ARP23", "ONEXPLAYER 2 PRO ARP23 EVA-01",
                "ONEXPLAYER 2 PRO ARP23P", "ONEXPLAYER 2 PRO ARP23P EVA-01"),
            new("onexplayer-3", "ONEXPLAYER 3", "ONEXPLAYER 3", "ONEXPLAYER-3"),
            new("onexplayer-apex", "ONEXPLAYER APEX", "ONEXPLAYER APEX", "ONEXPLAYERAPEX"),
        };

        private static readonly Lazy<ExperimentalHandheld?> Detected = new(Detect);
        internal static ExperimentalHandheld? Current => Detected.Value;

        internal static ExperimentalHandheld? Match(string maker, string boardMaker, string product, string board)
        {
            maker = maker.Trim().ToUpperInvariant();
            boardMaker = boardMaker.Trim().ToUpperInvariant();

            if (maker == "LENOVO" || boardMaker == "LENOVO") return Find(Legion, product);
            if (IsMsi(maker) || IsMsi(boardMaker)) return Find(Claw, board);

            // Some ONE-NETBOOK models expose their model string only as the baseboard product on Windows.
            if (IsOneNetbook(boardMaker) && Find(OneXPlayer, board) is { } device) return device;
            return IsOneNetbook(maker) ? Find(OneXPlayer, product) : null;
        }

        private static bool IsMsi(string maker) => maker is "MICRO-STAR INTERNATIONAL CO., LTD." or "MSI";
        private static bool IsOneNetbook(string maker) => maker is "ONE-NETBOOK TECHNOLOGY CO., LTD." or "ONE-NETBOOK";

        private static ExperimentalHandheld? Find(ExperimentalHandheld[] models, string id)
        {
            id = id.Trim();
            return Array.Find(models, model => model.FirmwareIds.Contains(id, StringComparer.OrdinalIgnoreCase));
        }

        private static ExperimentalHandheld? Detect()
        {
            try
            {
                using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
                string Read(string field) => bios?.GetValue(field) as string ?? "";
                string maker = Read("SystemManufacturer"), product = Read("SystemProductName");
                string boardMaker = Read("BaseBoardManufacturer"), board = Read("BaseBoardProduct");
                var model = Match(maker, boardMaker, product, board);
                DebugLogger.Log($"[Device] experimental match: {model?.Name ?? "none"}; manufacturer '{maker}', product '{product}', "
                    + $"board manufacturer '{boardMaker}', board '{board}', BIOS '{Read("BIOSVersion")}'");
                return model;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Device] model check failed: {ex.Message}");
                return null;
            }
        }
    }
}

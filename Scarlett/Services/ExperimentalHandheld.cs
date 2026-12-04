using Microsoft.Win32;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// A handheld Scarlett recognizes but hasn't been confirmed on by its author: setup names it and marks its
    /// support experimental. Today that is the Lenovo Legion Go line-up.
    /// </summary>
    internal sealed record ExperimentalHandheld(string Id, string Name, params string[] FirmwareIds)
    {
        // The Legion Go models come from LegionModel, which also drives their power control and extra buttons.
        private static readonly ExperimentalHandheld[] Legion =
            LegionModel.Models.Select(model => new ExperimentalHandheld(model.Id, model.Name, model.ProductIds)).ToArray();

        /// <summary>Every model, for a list to pick from.</summary>
        internal static IReadOnlyList<ExperimentalHandheld> All => Legion;

        private static readonly Lazy<ExperimentalHandheld?> Detected = new(Detect);
        internal static ExperimentalHandheld? Current => Detected.Value;

        internal static ExperimentalHandheld? Match(string maker, string boardMaker, string product, string bios = "") =>
            LegionModel.Match(maker, boardMaker, product, bios) is { } legion ? Array.Find(Legion, model => model.Id == legion.Id) : null;

        private static ExperimentalHandheld? Detect()
        {
            try
            {
                using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
                string Read(string field) => bios?.GetValue(field) as string ?? "";
                string maker = Read("SystemManufacturer"), product = Read("SystemProductName");
                string boardMaker = Read("BaseBoardManufacturer"), board = Read("BaseBoardProduct");
                if (LegionModel.PreviewProduct is { } preview) (maker, boardMaker, product) = ("LENOVO", "LENOVO", preview);
                var model = Match(maker, boardMaker, product, Read("BIOSVersion"));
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

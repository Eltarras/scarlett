using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The names of the functions in Scarlett's administrator scripts. PowerShell looks a name up among its aliases before its
    /// functions, whatever the case, so a function named like an alias never runs: the HidHide set-up's "Cli" was Clear-Item.
    /// </summary>
    public sealed class ElevatedScriptNameTests
    {
        /// <summary>The aliases Windows PowerShell 5.1 starts with (Get-Alias, without a profile).</summary>
        private static readonly HashSet<string> Aliases = new("""
            % ? ac asnp cat cd CFS chdir clc clear clhy cli clp cls clv cnsn compare copy cp cpi cpp curl cvpa dbp del diff dir dnsn ebp echo epal epcsv epsn
            erase etsn exsn fc fhx fl foreach ft fw gal gbp gc gcb gci gcm gcs gdr ghy gi gin gjb gl gm gmo gp gps gpv group gsn gsnp gsv gtz gu gv gwmi h history
            icm iex ihy ii ipal ipcsv ipmo ipsn irm ise iwmi iwr kill lp ls man md measure mi mount move mp mv nal ndr ni nmo npssc nsn nv ogv oh popd ps pushd
            pwd r rbp rcjb rcsn rd rdr ren ri rjb rm rmdir rmo rni rnp rp rsn rsnp rujb rv rvpa rwmi sajb sal saps sasv sbp sc scb select set shcm si sl sleep sls
            sort sp spjb spps spsv start stz sujb sv swmi tee trcm type wget where wjb write
            """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

        [Fact]
        public void NoFunctionHasTheNameOfAnAlias()
        {
            var functions = ElevatedScripts.All.SelectMany(script => Regex.Matches(script.Text, @"\bfunction\s+(?:\w+:)?([\w-]+)")
                .Select(m => (script.Name, Function: m.Groups[1].Value))).Distinct().ToList();

            Assert.Contains(functions, f => f.Function == "ReadState");
            Assert.DoesNotContain(functions, f => Aliases.Contains(f.Function));
        }
    }
}

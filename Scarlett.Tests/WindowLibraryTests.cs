using Scarlett.Surfaces;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public class WindowLibraryTests
    {
        private static readonly WindowLine[] Lines =
        [
            new("Tidewalkers", "Epic", 60, 300, true), new("ember coast", "Steam", 90, 200, true),
            new("Harbor Lights", "Epic", 0, 0, true), new("Another", "Steam", 0, 0, false),
        ];

        private static string Order(WindowColumn column, bool descending) =>
            string.Join(",", WindowLibrary.Sort(Lines, l => l, column, descending).Select(l => l.Name[0]));

        [Fact]
        public void SortsByEachColumnBothWaysWithWhatIsNotInstalledLast()
        {
            Assert.Equal("e,H,T,A", Order(WindowColumn.Name, false));
            Assert.Equal("T,H,e,A", Order(WindowColumn.Name, true));
            Assert.Equal("H,T,e,A", Order(WindowColumn.Store, false));
            Assert.Equal("e,T,H,A", Order(WindowColumn.Played, true));
            Assert.Equal("H,T,e,A", Order(WindowColumn.Played, false));
            Assert.Equal("T,e,H,A", Order(WindowColumn.Last, true));
        }

        [Fact]
        public void AClickSortsByAColumnAndASecondTurnsItRound()
        {
            Assert.Equal((WindowColumn.Name, false), WindowLibrary.Clicked(WindowColumn.Last, true, WindowColumn.Name));
            Assert.Equal((WindowColumn.Name, true), WindowLibrary.Clicked(WindowColumn.Name, false, WindowColumn.Name));
            // The most played and the latest first.
            Assert.Equal((WindowColumn.Played, true), WindowLibrary.Clicked(WindowColumn.Name, false, WindowColumn.Played));
            Assert.Equal((WindowColumn.Last, true), WindowLibrary.Clicked(WindowColumn.Name, false, WindowColumn.Last));
        }
    }
}

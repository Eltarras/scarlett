using Scarlett.Controls;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class HintPoolTests
    {
        /// <summary>Stands in for a hint's elements: what it was built as, and its words now.</summary>
        private sealed class Hint
        {
            public string Glyph = "", Label = "";
            public int Relabels;
        }

        private sealed class Harness
        {
            public int Built;
            public readonly HintPool<Hint> Pool;

            public Harness() => Pool = new HintPool<Hint>(
                (glyph, label) => { Built++; return new Hint { Glyph = glyph, Label = label }; },
                (hint, label) => { hint.Label = label; hint.Relabels++; });

            public IReadOnlyList<Hint> Take(params (string, string)[] hints) => Pool.Take(hints);
        }

        private static readonly (string, string)[] Home = { ("A", "Play"), ("Y", "Close game"), ("≡", "Options"), ("⧉", "System") };
        private static readonly (string, string)[] Library = { ("A", "Play"), ("X", "Sort and filter"), ("Y", "Search"), ("B", "Home"), ("≡", "Options"), ("⧉", "System") };
        private static readonly (string, string)[] Store = { ("A", "Open"), ("Y", "Search"), ("B", "Home"), ("≡", "Options"), ("⧉", "System") };

        [Fact]
        public void GoingBackAndForthBetweenTabsBuildsNothingAndSetsNoWords()
        {
            var h = new Harness();
            var home = h.Take(Home);
            var library = h.Take(Library);
            var store = h.Take(Store);
            int built = h.Built;

            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(home, h.Take(Home));
                Assert.Equal(library, h.Take(Library));
                Assert.Equal(store, h.Take(Store));
            }
            Assert.Equal(built, h.Built);
            Assert.All(home.Concat(library).Concat(store), hint => Assert.Equal(0, hint.Relabels));
        }

        [Fact]
        public void EachHintHasItsGlyphAndWordsAndNoItemIsUsedTwice()
        {
            var h = new Harness();
            h.Take(Home);
            h.Take(Library);
            var store = h.Take(Store);
            Assert.Equal(Store.Select(s => s.Item1), store.Select(s => s.Glyph));
            Assert.Equal(Store.Select(s => s.Item2), store.Select(s => s.Label));

            // The same hint twice in one set gets two items.
            var twice = h.Take(("A", "Play"), ("A", "Play"));
            Assert.NotSame(twice[0], twice[1]);
        }

        [Fact]
        public void WordsThatKeepChangingReuseTheHintInThatPlace()
        {
            // Friends: "Play" and the friend's game, a new one for every friend.
            var h = new Harness();
            for (int i = 0; i < HintPool<Hint>.PerGlyph; i++) h.Take(("A", "Play game " + i), ("B", "Home"));
            int built = h.Built;
            var before = h.Take(("A", "Play game 100"), ("B", "Home"));
            var after = h.Take(("A", "Play game 101"), ("B", "Home"));
            Assert.Equal(built, h.Built);
            Assert.Same(before[0], after[0]);
            Assert.Equal("Play game 101", after[0].Label);
            // Never more kept than that per glyph, however many friends.
            for (int i = 0; i < 50; i++) h.Take(("A", "Play other " + i), ("B", "Home"));
            Assert.Equal(HintPool<Hint>.PerGlyph + 1, h.Pool.Count);
        }

        [Fact]
        public void ClearBuildsEveryHintAgain()
        {
            // The pad's faces or the theme's colours changed: what was built looks wrong.
            var h = new Harness();
            var home = h.Take(Home);
            h.Pool.Clear();
            Assert.Equal(0, h.Pool.Count);
            var again = h.Take(Home);
            Assert.All(again, hint => Assert.DoesNotContain(hint, home));
            Assert.Equal(Home.Length * 2, h.Built);
        }

        [Fact]
        public void APanelIsChangedOnlyWhereItsChildrenDiffer()
        {
            var a = new Hint { Label = "a" };
            var b = new Hint { Label = "b" };
            var c = new Hint { Label = "c" };
            var d = new Hint { Label = "d" };
            var panel = new List<Hint> { a, b, c };
            var shown = new List<Hint>(panel);
            int steps = 0;
            void RemoveAt(int i) { panel.RemoveAt(i); steps++; }
            void Insert(int i, Hint hint) { panel.Insert(i, hint); steps++; }

            // Nothing to do.
            Assert.False(PanelOrder.Match(shown, new[] { a, b, c }, RemoveAt, Insert));
            Assert.Equal(0, steps);

            // One taken out, one put in: the rest stay where they are.
            Assert.True(PanelOrder.Match(shown, new[] { a, d, c }, RemoveAt, Insert));
            Assert.Equal(new[] { a, d, c }, panel);
            Assert.Equal(panel, shown);
            Assert.Equal(2, steps);

            // A new order, fewer and more.
            PanelOrder.Match(shown, new[] { c, a }, RemoveAt, Insert);
            Assert.Equal(new[] { c, a }, panel);
            PanelOrder.Match(shown, new[] { b, c, d, a }, RemoveAt, Insert);
            Assert.Equal(new[] { b, c, d, a }, panel);
            Assert.Equal(panel, shown);
            PanelOrder.Match(shown, new Hint[0], RemoveAt, Insert);
            Assert.Empty(panel);
        }
    }
}

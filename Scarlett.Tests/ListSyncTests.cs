using Scarlett.Surfaces;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public class ListSyncTests
    {
        private sealed class Line(string id, string text)
        {
            public string Id { get; } = id;
            public string Text { get; set; } = text;
        }

        private static List<Line> Lines(string ids, string text) => ids.Select(c => new Line(c.ToString(), text)).ToList();

        [Theory]
        [InlineData("", "abc")]
        [InlineData("abc", "")]
        [InlineData("abc", "abc")]
        [InlineData("abc", "cab")]
        [InlineData("abcdef", "fxbda")]
        [InlineData("abc", "xyz")]
        [InlineData("abcd", "dcba")]
        public void TheListEndsAsWantedWithEveryLineUpToDate(string before, string after)
        {
            var shown = new ObservableCollection<Line>(Lines(before, "old"));
            ListSync.Match(shown, Lines(after, "new"), line => line.Id, (line, now) => line.Text = now.Text);
            Assert.Equal(after, string.Concat(shown.Select(line => line.Id)));
            Assert.All(shown, line => Assert.Equal("new", line.Text));
        }

        [Fact]
        public void ALineThatStaysIsTheSameOne()
        {
            var shown = new ObservableCollection<Line>(Lines("abc", "old"));
            var (a, c) = (shown[0], shown[2]);
            ListSync.Match(shown, Lines("cxa", "new"), line => line.Id, (line, now) => line.Text = now.Text);
            Assert.Same(c, shown[0]);
            Assert.Same(a, shown[2]);
        }

        [Fact]
        public void AnUnchangedListIsLeftAlone()
        {
            var shown = new ObservableCollection<Line>(Lines("abc", "old"));
            int changes = 0;
            shown.CollectionChanged += (_, _) => changes++;
            ListSync.Match(shown, Lines("abc", "new"), line => line.Id, (line, now) => line.Text = now.Text);
            Assert.Equal(0, changes);
        }
    }
}

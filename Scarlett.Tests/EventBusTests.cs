using Scarlett.HostApi;
using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class EventBusTests
    {
        private static readonly GameInfo Celeste = GameInfo.From(new Game { Key = "steam:504230", Source = GameSource.Steam, SourceId = "504230", Name = "Celeste" });

        [Fact]
        public void TheEventsBetweenScarlettsOwnScreensArentOfferedToPlugins()
        {
            Assert.Equal("setting.changed", new SettingChanged("HidePlayStats").Name);
            Assert.Equal("artwork.cleared", new ArtworkCleared().Name);
            Assert.DoesNotContain(EventNames.SettingChanged, EventNames.All);
            Assert.DoesNotContain(EventNames.ArtworkCleared, EventNames.All);
        }

        [Fact]
        public void AChangedSettingReachesTheShellThenTheScreensThenTheShellAgain()
        {
            // The order Settings relies on: the settings applied, the screens' own parts, then what is laid out again.
            var bus = new EventBus();
            var calls = new List<string>();
            bus.Subscribe<SettingChanged>(e => calls.Add("apply " + e.Setting));
            bus.Subscribe<SettingChanged>(e => { if (e.Setting == "HomeQuickResume") calls.Add("home"); });
            bus.Subscribe<SettingChanged>(e => { if (e.Setting == "HidePlayStats") calls.Add("library"); });
            bus.Subscribe<SettingChanged>(e => { if (e.Setting == "HomeQuickResume") calls.Add("rebuild"); });

            bus.Publish(new SettingChanged("HomeQuickResume"));
            calls.Add("back in Settings");
            bus.Publish(new SettingChanged("Clock24h"));

            Assert.Equal(new[] { "apply HomeQuickResume", "home", "rebuild", "back in Settings", "apply Clock24h" }, calls);
        }

        [Fact]
        public void TheEventNamesNeverChange()
        {
            // Plugins subscribe by these names (phase 6): a renamed event would silently stop every plugin that uses it.
            Assert.Equal(
                new[] { "device.sleep", "device.wake", "game.exited", "game.resumed", "game.started", "game.suspended", "library.changed" },
                EventNames.All.OrderBy(n => n, StringComparer.Ordinal));
            Assert.Equal("game.started", new GameStarted(Celeste).Name);
            Assert.Equal("game.exited", new GameExited(Celeste).Name);
            Assert.Equal("game.suspended", new GameSuspended(Celeste).Name);
            Assert.Equal("game.resumed", new GameResumed(Celeste).Name);
            Assert.Equal("library.changed", new LibraryChanged().Name);
            Assert.Equal("device.sleep", new DeviceSleep().Name);
            Assert.Equal("device.wake", new DeviceWake(true).Name);
        }

        [Fact]
        public void HandlersRunInTheOrderTheySubscribed()
        {
            var bus = new EventBus();
            var calls = new List<string>();
            bus.Subscribe<GameStarted>(_ => calls.Add("a"));
            bus.Subscribe<GameStarted>(_ => calls.Add("b"));
            bus.Subscribe<GameStarted>(_ => calls.Add("c"));
            bus.Publish(new GameStarted(Celeste));
            bus.Publish(new GameStarted(Celeste));
            Assert.Equal(new[] { "a", "b", "c", "a", "b", "c" }, calls);
        }

        [Fact]
        public void EachHandlerGetsOnlyItsOwnEventType()
        {
            var bus = new EventBus();
            var started = new List<GameInfo>();
            int exited = 0;
            bus.Subscribe<GameStarted>(e => started.Add(e.Game));
            bus.Subscribe<GameExited>(_ => exited++);
            bus.Publish(new GameStarted(Celeste));
            bus.Publish(new LibraryChanged());
            Assert.Equal(new[] { Celeste }, started);
            Assert.Equal(0, exited);
        }

        [Fact]
        public void NestedPublishesRunDepthFirst()
        {
            var bus = new EventBus();
            var calls = new List<string>();
            bus.Subscribe<DeviceSleep>(_ => { calls.Add("sleep 1"); bus.Publish(new DeviceWake(false)); });
            bus.Subscribe<DeviceSleep>(_ => calls.Add("sleep 2"));
            bus.Subscribe<DeviceWake>(_ => calls.Add("wake"));
            bus.Publish(new DeviceSleep());
            Assert.Equal(new[] { "sleep 1", "wake", "sleep 2" }, calls);
        }

        [Fact]
        public void DisposingASubscriptionStopsItAndLeavesTheOthers()
        {
            var bus = new EventBus();
            var calls = new List<string>();
            var a = bus.Subscribe<LibraryChanged>(_ => calls.Add("a"));
            bus.Subscribe<LibraryChanged>(_ => calls.Add("b"));
            bus.Publish(new LibraryChanged());
            a.Dispose();
            a.Dispose(); // twice is harmless
            bus.Publish(new LibraryChanged());
            Assert.Equal(new[] { "a", "b", "b" }, calls);
        }

        [Fact]
        public void TheLastSubscriptionGoneMeansNoSubscribers()
        {
            var bus = new EventBus();
            Assert.False(bus.HasSubscribers<LibraryChanged>());
            var s = bus.Subscribe<LibraryChanged>(_ => { });
            Assert.True(bus.HasSubscribers<LibraryChanged>());
            Assert.False(bus.HasSubscribers<DeviceSleep>());
            s.Dispose();
            Assert.False(bus.HasSubscribers<LibraryChanged>());
        }

        [Fact]
        public void AHandlerUnsubscribedDuringAPublishIsNotCalledByIt()
        {
            var bus = new EventBus();
            var calls = new List<string>();
            IDisposable? later = null;
            bus.Subscribe<LibraryChanged>(_ => { calls.Add("a"); later!.Dispose(); });
            later = bus.Subscribe<LibraryChanged>(_ => calls.Add("b"));
            bus.Publish(new LibraryChanged());
            Assert.Equal(new[] { "a" }, calls);
        }

        [Fact]
        public void AThrowingHandlerDoesNotStopTheOthersOrThePublisher()
        {
            var bus = new EventBus();
            var calls = new List<string>();
            bus.Subscribe<GameExited>(_ => calls.Add("before"));
            bus.Subscribe<GameExited>(_ => throw new InvalidOperationException("plugin bug"), owner: "example.plugin");
            bus.Subscribe<GameExited>(_ => calls.Add("after"));
            bus.Publish(new GameExited(Celeste)); // doesn't throw
            bus.Publish(new GameExited(Celeste));
            Assert.Equal(new[] { "before", "after", "before", "after" }, calls);
        }

        [Fact]
        public void APostedHandlerRunsWhereThePostPutsIt()
        {
            // Stands in for a dispatcher: calls wait here until the "thread" runs them.
            var queue = new Queue<Action>();
            var bus = new EventBus();
            var calls = new List<string>();
            bus.Subscribe<GameSuspended>(_ => calls.Add("posted"), post: queue.Enqueue);
            bus.Subscribe<GameSuspended>(_ => calls.Add("inline"));
            bus.Publish(new GameSuspended(Celeste));
            Assert.Equal(new[] { "inline" }, calls);
            Assert.Single(queue);
            queue.Dequeue()();
            Assert.Equal(new[] { "inline", "posted" }, calls);
        }

        [Fact]
        public void APostedHandlerIsIsolatedAndSkippedOnceDisposed()
        {
            var queue = new Queue<Action>();
            var bus = new EventBus();
            int calls = 0;
            bus.Subscribe<GameResumed>(_ => throw new InvalidOperationException("plugin bug"), owner: "example.plugin", post: queue.Enqueue);
            var counted = bus.Subscribe<GameResumed>(_ => calls++, post: queue.Enqueue);
            bus.Publish(new GameResumed(Celeste));
            queue.Dequeue()(); // the throw stays inside the posted call
            counted.Dispose(); // gone before its turn came
            queue.Dequeue()();
            Assert.Equal(0, calls);
        }

        [Fact]
        public void APostThatThrowsDoesNotStopTheOthers()
        {
            var bus = new EventBus();
            int calls = 0;
            bus.Subscribe<DeviceWake>(_ => calls++, post: _ => throw new InvalidOperationException("dispatcher gone"));
            bus.Subscribe<DeviceWake>(_ => calls++);
            bus.Publish(new DeviceWake(true));
            Assert.Equal(1, calls);
        }

        [Fact]
        public void ALazyEventIsBuiltOnlyWhenSomethingListens()
        {
            var bus = new EventBus();
            int built = 0;
            bus.Publish(() => { built++; return new LibraryChanged(); });
            Assert.Equal(0, built);

            var got = new List<LibraryChanged>();
            bus.Subscribe<LibraryChanged>(got.Add);
            bus.Publish(() => { built++; return new LibraryChanged(); });
            Assert.Equal(1, built);
            Assert.Single(got);

            bus.Publish<LibraryChanged>(() => null); // nothing to publish
            bus.Publish<LibraryChanged>(() => throw new InvalidOperationException("lookup failed")); // logged, not thrown
            Assert.Single(got);
        }
    }

    public sealed class GameLifecycleTests
    {
        [Fact]
        public void AGameSeenForTheFirstTimeTakesAnyEvent()
        {
            var lifecycle = new GameLifecycle();
            Assert.True(lifecycle.Move("steam:1", GameState.Suspended));
            Assert.True(lifecycle.Move("steam:2", GameState.Exited));
            Assert.True(lifecycle.Move("steam:3", GameState.Running));
        }

        [Fact]
        public void TheSameStateTwiceIsReportedOnce()
        {
            // Closed from Quick Resume, then also seen gone by the launch's own watch: one game.exited.
            var lifecycle = new GameLifecycle();
            Assert.True(lifecycle.Move("steam:1", GameState.Running));
            Assert.True(lifecycle.Move("steam:1", GameState.Suspended));
            Assert.True(lifecycle.Move("steam:1", GameState.Exited));
            Assert.False(lifecycle.Move("steam:1", GameState.Exited));
        }

        [Fact]
        public void AFailedCloseFrozenAgainIsNotASecondSuspend()
        {
            var lifecycle = new GameLifecycle();
            Assert.True(lifecycle.Move("xbox:forza", GameState.Suspended));
            Assert.False(lifecycle.Move("xbox:forza", GameState.Suspended));
        }

        [Fact]
        public void AGameCanBePlayedAgainAfterItEnded()
        {
            var lifecycle = new GameLifecycle();
            Assert.True(lifecycle.Move("steam:1", GameState.Running));
            Assert.True(lifecycle.Move("steam:1", GameState.Exited));
            Assert.True(lifecycle.Move("steam:1", GameState.Running));
            Assert.True(lifecycle.Move("steam:1", GameState.Suspended));
            Assert.True(lifecycle.Move("steam:1", GameState.Running)); // resumed
        }
    }
}

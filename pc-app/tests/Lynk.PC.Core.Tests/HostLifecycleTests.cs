using Lynk.PC.Core;

namespace Lynk.PC.Core.Tests;

public class HostLifecycleTests
{
    private static HostStatusSnapshot S(HostState s, string? session = null) => new(s, session);

    [Theory]
    [InlineData(HostState.Offline)]
    [InlineData(HostState.Error)]
    public void StartRequested_moves_to_Starting(HostState from)
    {
        var r = HostLifecycle.Apply(S(from), new HostEvent.StartRequested());
        Assert.True(r.Accepted);
        Assert.Equal(HostState.Starting, r.Snapshot.State);
        Assert.Null(r.Snapshot.ErrorCode);
    }

    [Fact]
    public void Starting_to_Ready_to_Streaming_and_back()
    {
        var ready = HostLifecycle.Apply(S(HostState.Starting), new HostEvent.BecameReady());
        Assert.Equal(HostState.Ready, ready.Snapshot.State);

        var streaming = HostLifecycle.Apply(ready.Snapshot, new HostEvent.SessionStarted("s1"));
        Assert.True(streaming.Accepted);
        Assert.Equal(HostState.Streaming, streaming.Snapshot.State);
        Assert.Equal("s1", streaming.Snapshot.ActiveSessionId);

        var ended = HostLifecycle.Apply(streaming.Snapshot, new HostEvent.SessionEnded());
        Assert.Equal(HostState.Ready, ended.Snapshot.State);
        Assert.Null(ended.Snapshot.ActiveSessionId);
    }

    [Theory]
    [InlineData(HostState.Starting)]
    [InlineData(HostState.Ready)]
    [InlineData(HostState.Streaming)]
    public void Failed_moves_to_Error_with_details_and_drops_session(HostState from)
    {
        var r = HostLifecycle.Apply(S(from, from == HostState.Streaming ? "s1" : null),
            new HostEvent.Failed("sunshine_missing", "Sunshine is not installed"));
        Assert.True(r.Accepted);
        Assert.Equal(HostState.Error, r.Snapshot.State);
        Assert.Equal("sunshine_missing", r.Snapshot.ErrorCode);
        Assert.Null(r.Snapshot.ActiveSessionId);
    }

    [Theory]
    [InlineData(HostState.Ready)]
    [InlineData(HostState.Streaming)]
    public void DependencyLost_returns_to_Starting(HostState from)
    {
        var r = HostLifecycle.Apply(S(from, from == HostState.Streaming ? "s1" : null), new HostEvent.DependencyLost());
        Assert.True(r.Accepted);
        Assert.Equal(HostState.Starting, r.Snapshot.State);
        Assert.Null(r.Snapshot.ActiveSessionId);
    }

    [Theory]
    [InlineData(HostState.Starting)]
    [InlineData(HostState.Ready)]
    [InlineData(HostState.Streaming)]
    [InlineData(HostState.Error)]
    public void Stopped_moves_to_Offline_from_any_running_state(HostState from)
    {
        var r = HostLifecycle.Apply(S(from), new HostEvent.Stopped());
        Assert.True(r.Accepted);
        Assert.Equal(HostState.Offline, r.Snapshot.State);
    }

    [Fact]
    public void Stopped_while_Offline_is_rejected()
        => AssertRejected(HostState.Offline, new HostEvent.Stopped());

    [Fact]
    public void Cannot_become_Ready_without_starting()
    {
        AssertRejected(HostState.Offline, new HostEvent.BecameReady());
        AssertRejected(HostState.Error, new HostEvent.BecameReady());
        AssertRejected(HostState.Streaming, new HostEvent.BecameReady());
    }

    [Fact]
    public void Cannot_start_session_unless_Ready()
    {
        AssertRejected(HostState.Offline, new HostEvent.SessionStarted("s"));
        AssertRejected(HostState.Starting, new HostEvent.SessionStarted("s"));
        AssertRejected(HostState.Streaming, new HostEvent.SessionStarted("s2"));
        AssertRejected(HostState.Error, new HostEvent.SessionStarted("s"));
    }

    [Fact]
    public void SessionStarted_requires_a_session_id()
        => AssertRejected(HostState.Ready, new HostEvent.SessionStarted(" "));

    [Fact]
    public void SessionEnded_only_valid_while_Streaming()
    {
        AssertRejected(HostState.Ready, new HostEvent.SessionEnded());
        AssertRejected(HostState.Starting, new HostEvent.SessionEnded());
    }

    [Fact]
    public void Failed_is_rejected_when_Offline_or_already_Error()
    {
        AssertRejected(HostState.Offline, new HostEvent.Failed("x", "y"));
        AssertRejected(HostState.Error, new HostEvent.Failed("x", "y"));
    }

    [Fact]
    public void StartRequested_is_rejected_when_already_running()
    {
        AssertRejected(HostState.Starting, new HostEvent.StartRequested());
        AssertRejected(HostState.Ready, new HostEvent.StartRequested());
        AssertRejected(HostState.Streaming, new HostEvent.StartRequested());
    }

    [Fact]
    public void Rejected_event_leaves_snapshot_unchanged()
    {
        var before = S(HostState.Ready);
        var r = HostLifecycle.Apply(before, new HostEvent.SessionEnded());
        Assert.False(r.Accepted);
        Assert.Same(before, r.Snapshot);
    }

    [Theory]
    [InlineData(HostState.Offline, null)]
    [InlineData(HostState.Starting, "starting")]
    [InlineData(HostState.Ready, "ready")]
    [InlineData(HostState.Streaming, "streaming")]
    [InlineData(HostState.Error, "error")]
    public void ToApiName_matches_contract_and_hides_offline(HostState state, string? expected)
        => Assert.Equal(expected, state.ToApiName());

    [Fact]
    public void Manager_raises_Changed_only_for_accepted_events()
    {
        var m = new HostLifecycleManager();
        var seen = new List<HostState>();
        m.Changed += (_, s) => seen.Add(s.State);

        Assert.False(m.TryApply(new HostEvent.BecameReady()));
        Assert.True(m.TryApply(new HostEvent.StartRequested()));
        Assert.True(m.TryApply(new HostEvent.BecameReady()));

        Assert.Equal([HostState.Starting, HostState.Ready], seen);
        Assert.Equal(HostState.Ready, m.Current.State);
    }

    private static void AssertRejected(HostState from, HostEvent evt)
    {
        var before = S(from);
        var r = HostLifecycle.Apply(before, evt);
        Assert.False(r.Accepted);
        Assert.Equal(from, r.Snapshot.State);
    }
}

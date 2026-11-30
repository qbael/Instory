using Instory.API.Models;
using Instory.API.Models.Enums;
using Instory.API.Services.impl;
using Microsoft.AspNetCore.SignalR;

namespace Instory.Tests.Services;

public class CallSessionStoreTests
{
    private readonly TestClock _clock = new();
    private CallSessionStore CreateStore() => new(_clock);

    [Fact]
    public void DirectCall_RingsUntilAccepted_AndEndsForBothParticipants()
    {
        var store = CreateStore();
        var ringing = store.Start(10, ChatType.Direct, [1, 2], 1, "caller");
        var id = ringing.Snapshot.CallId;

        Assert.Equal("ringing", ringing.Snapshot.Status);
        Assert.Equal("audio", ringing.Snapshot.Media);
        Assert.NotNull(ringing.Snapshot.RingExpiresAt);
        Assert.Throws<HubException>(() => Signal(store, id, 1, "caller", 2));

        _clock.Advance(TimeSpan.FromSeconds(5));
        var active = store.Join(id, 2, "recipient");
        Assert.Equal("active", active.Snapshot.Status);
        Assert.True(active.Snapshot.Revision > ringing.Snapshot.Revision);
        Assert.Equal("recipient", Signal(store, id, 1, "caller", 2).ConnectionId);
        Assert.Equal("caller", Signal(store, id, 2, "recipient", 1).ConnectionId);
        var callerParticipationId = active.Snapshot.Participants.Single(p => p.UserId == 1).ParticipationId;
        Assert.Throws<HubException>(() => store.ConfirmConnected(id, 1, "other-tab", callerParticipationId));
        store.ConfirmConnected(id, 1, "caller", callerParticipationId);
        _clock.Advance(TimeSpan.FromSeconds(3));
        var recipientParticipationId = active.Snapshot.Participants.Single(p => p.UserId == 2).ParticipationId;
        store.ConfirmConnected(id, 2, "recipient", recipientParticipationId);
        _clock.Advance(TimeSpan.FromMilliseconds(9500));

        var ended = store.Leave(id, 2, "recipient");
        Assert.Equal("ended", ended.Snapshot.Status);
        Assert.Equal(2, ended.SummarySenderId);
        Assert.Equal(12, ended.DurationSeconds);
        Assert.Equal<int>([1, 2], ended.Audience);
        Assert.Empty(ended.Snapshot.Participants);
        Assert.Null(store.Get(10, 1));
    }

    [Fact]
    public void VideoInvitation_IsTypedDirectOnly_AndSupportsDeclineAndCancel()
    {
        var store = CreateStore();
        Assert.Throws<HubException>(() =>
            store.Start(20, ChatType.Group, [1, 2, 3], 1, "caller", media: CallMedia.Video));
        var invite = store.Start(10, ChatType.Direct, [1, 2], 1, "caller", media: CallMedia.Video);
        var id = invite.Snapshot.CallId;

        Assert.Equal("video", invite.Snapshot.Media);
        Assert.Equal("ringing", invite.Snapshot.Status);
        Assert.Equal<int>([1, 2], invite.Audience);
        Assert.Throws<HubException>(() => store.Start(10, ChatType.Direct, [1, 2], 1, "caller"));
        Assert.Throws<HubException>(() => store.Join(id, 3, "outsider"));
        Assert.Throws<HubException>(() => store.Decline(id, 3));
        var declined = store.Decline(id, 2);
        Assert.Equal("video", declined.Snapshot.Media);
        Assert.Equal("declined", declined.Snapshot.EndReason);
        Assert.Null(declined.SummarySenderId);

        var second = store.Start(10, ChatType.Direct, [1, 2], 1, "caller", media: CallMedia.Video);
        Assert.Equal("cancelled", store.Leave(second.Snapshot.CallId, 1, "caller").Snapshot.EndReason);
    }

    [Fact]
    public void VideoInvitation_CanBeAcceptedAndKeepsItsMediaType()
    {
        var store = CreateStore();
        var invitation = store.Start(10, ChatType.Direct, [1, 2], 1, "caller", media: CallMedia.Video);
        var id = invitation.Snapshot.CallId;

        var active = store.JoinVideo(id, 2, "recipient", false).Snapshot;
        Assert.Equal("active", active.Status);
        Assert.Equal("video", active.Media);
        Assert.True(active.Participants.Single(p => p.UserId == 1).CameraOn);
        Assert.False(active.Participants.Single(p => p.UserId == 2).CameraOn);
        Assert.Throws<HubException>(() => store.SetCamera(id, 2, "other-tab", true));
        Assert.Throws<HubException>(() => store.SetCamera(id, 3, "outsider", true));
        var cameraOn = store.SetCamera(id, 2, "recipient", true).Snapshot;
        Assert.True(cameraOn.Participants.Single(p => p.UserId == 2).CameraOn);
        Assert.Equal(cameraOn.Revision, store.SetCamera(id, 2, "recipient", true).Snapshot.Revision);
        Assert.False(store.SetCamera(id, 2, "recipient", false).Snapshot.Participants.Single(p => p.UserId == 2).CameraOn);
        Assert.Equal("recipient", Signal(store, id, 1, "caller", 2).ConnectionId);
        Assert.Equal("caller", Signal(store, id, 2, "recipient", 1).ConnectionId);
        var ended = store.Leave(id, 2, "recipient");
        Assert.Equal("video", ended.Snapshot.Media);
        Assert.Null(ended.SummarySenderId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConnectedVideoCall_RecordsOneCompletion(bool disconnected)
    {
        var store = CreateStore();
        var invitation = store.Start(10, ChatType.Direct, [1, 2], 1, "caller", media: CallMedia.Video);
        var id = invitation.Snapshot.CallId;
        var active = store.JoinVideo(id, 2, "recipient", false).Snapshot;
        foreach (var participant in active.Participants)
        {
            var connection = participant.UserId == 1 ? "caller" : "recipient";
            store.ConfirmConnected(id, participant.UserId, connection, participant.ParticipationId);
        }

        var ended = disconnected
            ? Assert.Single(store.Disconnect(2, "recipient"))
            : store.Leave(id, 2, "recipient");

        Assert.Equal("video", ended.Snapshot.Media);
        Assert.Equal(2, ended.SummarySenderId);
        Assert.Throws<HubException>(() => store.Leave(id, 1, "caller"));
        Assert.Empty(store.Disconnect(1, "caller"));
    }

    [Fact]
    public void DirectCall_RecoversByPrivateKeyButOnlyWhileActive()
    {
        var store = CreateStore();
        var key = Guid.NewGuid();
        var id = store.Start(10, ChatType.Direct, [1, 2], 1, "caller", resumeKey: key, media: CallMedia.Video).Snapshot.CallId;
        Assert.Null(store.GetIncoming(1));
        Assert.Null(store.GetIncoming(3));
        Assert.Equal(id, store.GetIncoming(2)?.CallId);
        Assert.Throws<HubException>(() => store.ResumeDirect(id, 1, "new", key));

        store.JoinVideo(id, 2, "recipient", false);
        Assert.Null(store.GetIncoming(2));
        Assert.Contains(Assert.Single(store.Disconnect(1, "caller")).Snapshot.Participants,
            participant => participant.UserId == 1 && participant.Reconnecting);
        Assert.Throws<HubException>(() => store.ResumeDirect(id, 1, "new", Guid.NewGuid()));
        Assert.DoesNotContain(store.ResumeDirect(id, 1, "new", key).Snapshot.Participants, participant => participant.Reconnecting);
        Assert.Empty(store.Disconnect(1, "caller"));
    }

    [Fact]
    public void GroupCall_ChecksMembershipAndRoutesSignalsToTheJoiningTab()
    {
        var store = CreateStore();
        var call = store.Start(10, ChatType.Group, [1, 2, 3], 1, "one");
        var id = call.Snapshot.CallId;

        Assert.Null(store.Get(10, 4));
        Assert.DoesNotContain(4, call.Audience);
        Assert.Throws<HubException>(() => store.Join(id, 4, "outsider"));
        Assert.Throws<HubException>(() => Signal(store, id, 1, "one", 3));
        store.Join(id, 2, "two");

        Assert.Throws<HubException>(() => store.Join(id, 2, "other-tab"));
        Assert.Throws<HubException>(() => Signal(store, id, 2, "other-tab", 1));
        Assert.Equal("two", Signal(store, id, 1, "one", 2).ConnectionId);
        Assert.Empty(store.Disconnect(2, "other-tab"));
    }

    [Fact]
    public void GroupCall_StaysActiveWhenOneMemberLeavesAndCanBeRejoined()
    {
        var store = CreateStore();
        var id = store.Start(10, ChatType.Group, [1, 2, 3], 1, "one").Snapshot.CallId;
        var second = store.Start(10, ChatType.Group, [1, 2, 3], 2, "two");
        Assert.Equal(id, second.Snapshot.CallId);
        store.Join(id, 3, "three");

        var updated = Assert.Single(store.Disconnect(3, "three")).Snapshot;
        Assert.Equal("active", updated.Status);
        Assert.Equal<int>([1, 2], updated.Participants.Select(p => p.UserId));
        Assert.Equal("two", Signal(store, id, 1, "one", 2).ConnectionId);

        store.Join(id, 3, "new-three");
        var muted = store.SetMuted(id, 3, "new-three", true).Snapshot;
        Assert.Contains(muted.Participants, p => p.UserId == 3 && p.Muted);
        Assert.Equal("new-three", Signal(store, id, 1, "one", 3).ConnectionId);
        store.Leave(id, 1, "one");
        store.Leave(id, 2, "two");
        Assert.Equal("ended", store.Leave(id, 3, "new-three").Snapshot.Status);
    }

    [Fact]
    public void RingingCall_ReservesBothUsersUntilTimeout()
    {
        var store = CreateStore();
        var id = store.Start(10, ChatType.Direct, [1, 2], 1, "one").Snapshot.CallId;
        Assert.Throws<HubException>(() => store.Start(20, ChatType.Direct, [2, 3], 3, "three"));

        _clock.Advance(TimeSpan.FromSeconds(45));
        Assert.Throws<HubException>(() => store.Join(id, 2, "two"));
        Assert.Equal("unanswered", Assert.Single(store.ExpireCalls()).Snapshot.EndReason);
        Assert.Equal("ringing", store.Start(20, ChatType.Direct, [2, 3], 3, "three").Snapshot.Status);
    }

    [Fact]
    public void RingingCall_CanBeDeclinedByRecipientOrCancelledByCaller()
    {
        var store = CreateStore();
        var id = store.Start(10, ChatType.Direct, [1, 2], 1, "one").Snapshot.CallId;
        Assert.Throws<HubException>(() => store.Decline(id, 1));
        Assert.Throws<HubException>(() => store.Decline(id, 3));
        var declined = store.Decline(id, 2);
        Assert.Equal("declined", declined.Snapshot.EndReason);
        Assert.Null(declined.SummarySenderId);

        var anotherId = store.Start(10, ChatType.Direct, [1, 2], 1, "one").Snapshot.CallId;
        var cancelled = store.Leave(anotherId, 1, "one");
        Assert.Equal("cancelled", cancelled.Snapshot.EndReason);
        Assert.Null(cancelled.SummarySenderId);
    }

    [Fact]
    public void GroupCall_RejectsSignalsAddressedToAnEarlierParticipationOnTheSameConnection()
    {
        var store = CreateStore();
        var call = store.Start(10, ChatType.Group, [1, 2], 1, "one").Snapshot;
        var previous = store.Join(call.CallId, 2, "two").Snapshot;
        store.Leave(call.CallId, 2, "two");
        var current = store.Join(call.CallId, 2, "two").Snapshot;
        var sender = previous.Participants.Single(p => p.UserId == 1).ParticipationId;
        var oldTarget = previous.Participants.Single(p => p.UserId == 2).ParticipationId;
        var newTarget = current.Participants.Single(p => p.UserId == 2).ParticipationId;
        Assert.NotEqual(oldTarget, newTarget);
        Assert.Throws<HubException>(() => store.GetSignalTarget(call.CallId, 1, "one", sender, 2, oldTarget));
        Assert.Throws<HubException>(() => store.GetSignalTarget(call.CallId, 2, "two", oldTarget, 1, sender));
        Assert.Equal("two", store.GetSignalTarget(call.CallId, 1, "one", sender, 2, newTarget).ConnectionId);
    }

    [Fact]
    public void GroupReconnect_RequiresPrivateKeyAndRebuildsOnlyTheReturningParticipation()
    {
        var store = CreateStore();
        var key = Guid.NewGuid();
        var id = store.Start(10, ChatType.Group, [1, 2, 3], 1, "one").Snapshot.CallId;
        store.Join(id, 2, "two");
        var initial = store.Join(id, 3, "three", key).Snapshot;
        store.SetMuted(id, 3, "three", true);

        var update = Assert.Single(store.Disconnect(3, "three"));
        Assert.Contains(update.Snapshot.Participants, p => p.UserId == 3 && p.Reconnecting);
        Assert.DoesNotContain(4, update.Audience);
        Assert.Equal("two", Signal(store, id, 1, "one", 2).ConnectionId);
        Assert.Throws<HubException>(() => Signal(store, id, 1, "one", 3));
        Assert.Throws<HubException>(() => store.ResumeGroup(id, 3, "other-tab", Guid.NewGuid()));
        Assert.Throws<HubException>(() => store.ResumeGroup(id, 4, "outsider", key));

        _clock.Advance(TimeSpan.FromSeconds(19));
        var resumed = store.ResumeGroup(id, 3, "new-three", key).Snapshot;
        var three = resumed.Participants.Single(p => p.UserId == 3);
        Assert.False(three.Reconnecting);
        Assert.True(three.Muted);
        Assert.NotEqual(initial.Participants.Single(p => p.UserId == 3).ParticipationId, three.ParticipationId);
        Assert.Equal(initial.Participants.Where(p => p.UserId != 3), resumed.Participants.Where(p => p.UserId != 3));
        Assert.Equal("new-three", Signal(store, id, 1, "one", 3).ConnectionId);
        Assert.Empty(store.Disconnect(3, "three"));
        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Empty(store.ExpireCalls());
    }

    [Fact]
    public void GroupReconnect_PurgesClosedTabsAfterGraceAndEndsAnEmptyCall()
    {
        var store = CreateStore();
        var key = Guid.NewGuid();
        var id = store.Start(10, ChatType.Group, [1, 2], 1, "one", key).Snapshot.CallId;
        store.Join(id, 2, "two");

        store.Disconnect(1, "one");
        _clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Throws<HubException>(() => store.ResumeGroup(id, 1, "new-one", key));
        var remaining = Assert.Single(store.ExpireCalls()).Snapshot;
        Assert.Equal("active", remaining.Status);
        Assert.Equal(2, Assert.Single(remaining.Participants).UserId);

        store.Join(id, 1, "returning", key);
        store.Leave(id, 2, "two");
        store.Disconnect(1, "returning");
        _clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal("ended", Assert.Single(store.ExpireCalls()).Snapshot.Status);
        Assert.Null(store.Get(10, 1));
    }

    private static CallSignalRoute Signal(CallSessionStore store, Guid id, int sender, string connection, int target)
    {
        var snapshot = store.Get(10, sender)!;
        var senderId = snapshot.Participants.SingleOrDefault(p => p.UserId == sender)?.ParticipationId ?? Guid.Empty;
        var targetId = snapshot.Participants.SingleOrDefault(p => p.UserId == target)?.ParticipationId ?? Guid.Empty;
        return store.GetSignalTarget(id, sender, connection, senderId, target, targetId);
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => _now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => (_now - DateTimeOffset.UnixEpoch).Ticks;
        public void Advance(TimeSpan elapsed) => _now += elapsed;
    }
}

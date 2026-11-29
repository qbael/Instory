using Instory.API.Models;
using Microsoft.AspNetCore.SignalR;

namespace Instory.API.Calls;

public record CallParticipant(int UserId, bool Muted, Guid ParticipationId, bool Reconnecting, bool CameraOn);
public record CallSignalRoute(int ChatId, string ConnectionId, long Revision);
public enum CallMedia { Audio, Video }

public record CallSnapshot(Guid CallId, int ChatId, string Kind, string Media, int CallerId,
    string Status, string? EndReason, long Revision, DateTimeOffset? RingExpiresAt,
    IReadOnlyList<CallParticipant> Participants);
public record CallChange(CallSnapshot Snapshot, IReadOnlyList<int> Audience, int? SummarySenderId = null,
    int? DurationSeconds = null);

public sealed class CallSessionStore(TimeProvider clock)
{
    private static readonly TimeSpan RingTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan ReconnectGrace = TimeSpan.FromSeconds(20);
    private const int MaxGroupParticipants = 6;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, Session> _calls = [];
    private long _revision;

    private sealed record Connection(string? ConnectionId, Guid ParticipationId, Guid? ResumeKey,
        bool Muted = false, DateTimeOffset? ReconnectDeadline = null, bool CameraOn = false);

    private sealed class Session(int chatId, ChatType kind, CallMedia media, int callerId, int[] audience, DateTimeOffset? expiresAt)
    {
        public Guid Id { get; } = Guid.NewGuid();
        public int ChatId { get; } = chatId;
        public ChatType Kind { get; } = kind;
        public CallMedia Media { get; } = media;
        public int CallerId { get; } = callerId;
        public int[] Audience { get; } = audience;
        public DateTimeOffset? ExpiresAt { get; set; } = expiresAt;
        public Dictionary<int, Connection> Participants { get; } = [];
        public long Revision { get; set; }
        public long? ConnectedTimestamp { get; set; }
    }

    public CallChange Start(int chatId, ChatType kind, int[] audience, int userId, string connectionId,
        Guid? resumeKey = null, CallMedia media = CallMedia.Audio)
    {
        lock (_gate)
        {
            if (!audience.Contains(userId))
                throw new HubException("not_a_chat_member");

            if (media == CallMedia.Video && kind != ChatType.Direct)
                throw new HubException("video_requires_direct_chat");

            var existing = _calls.Values.FirstOrDefault(call => call.ChatId == chatId);
            if (existing != null)
            {
                if (IsExpired(existing))
                    throw new HubException("call_unavailable");

                if (kind == ChatType.Group)
                    return Join(existing, userId, connectionId, resumeKey);

                if (existing.Media == media && existing.CallerId == userId && OwnsConnection(existing, userId, connectionId))
                    return Current(existing);

                throw new HubException("call_already_exists");
            }

            if (kind == ChatType.Direct && audience.Length != 2)
                throw new HubException("invalid_direct_chat");

            EnsureAvailable(userId);
            if (kind == ChatType.Direct)
                EnsureAvailable(audience.Single(id => id != userId));

            var expiresAt = kind == ChatType.Direct ? clock.GetUtcNow() + RingTimeout : (DateTimeOffset?)null;
            var call = new Session(chatId, kind, media, userId, [.. audience], expiresAt);
            call.Participants.Add(userId, new(connectionId, Guid.NewGuid(), resumeKey,
                CameraOn: media == CallMedia.Video));
            _calls.Add(call.Id, call);
            return Changed(call);
        }
    }

    public CallSnapshot? Get(int chatId, int userId)
    {
        lock (_gate)
        {
            var call = _calls.Values.FirstOrDefault(c => c.ChatId == chatId && c.Audience.Contains(userId));
            return call == null || IsExpired(call) ? null : Snapshot(call);
        }
    }

    public CallSnapshot? GetIncoming(int userId)
    {
        lock (_gate)
        {
            var call = _calls.Values.FirstOrDefault(c => c.ExpiresAt != null && c.CallerId != userId &&
                c.Audience.Contains(userId) && !IsExpired(c));
            return call == null ? null : Snapshot(call);
        }
    }

    public CallChange Join(Guid callId, int userId, string connectionId, Guid? resumeKey = null)
    {
        lock (_gate)
        {
            var call = Find(callId, userId);
            if (call.Media != CallMedia.Audio)
                throw new HubException("audio_call_required");
            return Join(call, userId, connectionId, resumeKey);
        }
    }

    public CallChange JoinVideo(Guid callId, int userId, string connectionId, bool cameraOn, Guid? resumeKey = null)
    {
        lock (_gate)
        {
            var call = Find(callId, userId);
            if (call.Media != CallMedia.Video)
                throw new HubException("video_call_required");

            return Join(call, userId, connectionId, resumeKey, cameraOn);
        }
    }

    private CallChange Join(Session call, int userId, string connectionId, Guid? resumeKey, bool cameraOn = false)
    {
        if (!call.Audience.Contains(userId))
            throw new HubException("call_unavailable");

        if (call.Participants.ContainsKey(userId))
        {
            RequireOwner(call, userId, connectionId);
            return Current(call);
        }

        if (call.Kind == ChatType.Group && call.Participants.Count >= MaxGroupParticipants)
            throw new HubException("call_full");

        EnsureAvailable(userId, call.Id);
        call.Participants.Add(userId, new(connectionId, Guid.NewGuid(), resumeKey,
            CameraOn: cameraOn));
        call.ExpiresAt = null;
        return Changed(call);
    }

    public CallChange ResumeGroup(Guid callId, int userId, string connectionId, Guid resumeKey) =>
        Resume(callId, userId, connectionId, resumeKey, ChatType.Group);

    public CallChange ResumeDirect(Guid callId, int userId, string connectionId, Guid resumeKey) =>
        Resume(callId, userId, connectionId, resumeKey, ChatType.Direct);

    private CallChange Resume(Guid callId, int userId, string connectionId, Guid resumeKey, ChatType kind)
    {
        lock (_gate)
        {
            var call = Find(callId, userId);
            if (call.Kind != kind || call.ExpiresAt != null ||
                !call.Participants.TryGetValue(userId, out var participant) ||
                participant.ResumeKey != resumeKey || participant.ReconnectDeadline <= clock.GetUtcNow())
                throw new HubException("call_unavailable");

            if (participant.ConnectionId == connectionId)
                return Current(call);

            call.Participants[userId] = participant with
            {
                ConnectionId = connectionId,
                ParticipationId = Guid.NewGuid(),
                ReconnectDeadline = null
            };
            return Changed(call);
        }
    }

    public void ConfirmConnected(Guid callId, int userId, string connectionId, Guid participationId)
    {
        lock (_gate)
        {
            var call = Find(callId, userId);
            RequireOwner(call, userId, connectionId);
            if (call.Kind != ChatType.Direct || call.ExpiresAt != null ||
                call.Participants[userId].ParticipationId != participationId)
                throw new HubException("call_unavailable");

            call.ConnectedTimestamp ??= clock.GetTimestamp();
        }
    }

    public CallChange Decline(Guid callId, int userId)
    {
        lock (_gate)
        {
            var call = Find(callId, userId);
            if (call.ExpiresAt == null || call.CallerId == userId)
                throw new HubException("cannot_decline_call");

            return End(call, "declined");
        }
    }

    public CallChange Leave(Guid callId, int userId, string connectionId)
    {
        lock (_gate)
        {
            var call = Find(callId, userId);
            RequireOwner(call, userId, connectionId);
            return RemoveParticipant(call, userId, call.ExpiresAt != null ? "cancelled" : "ended");
        }
    }

    public CallChange SetMuted(Guid callId, int userId, string connectionId, bool muted)
    {
        lock (_gate)
        {
            var call = Find(callId, userId);
            RequireOwner(call, userId, connectionId);
            call.Participants[userId] = call.Participants[userId] with { Muted = muted };
            return Changed(call);
        }
    }

    public CallChange SetCamera(Guid callId, int userId, string connectionId, bool cameraOn)
    {
        lock (_gate)
        {
            var call = Find(callId, userId);
            RequireOwner(call, userId, connectionId);
            if (call.Media != CallMedia.Video)
                throw new HubException("video_call_required");

            var participant = call.Participants[userId];
            if (participant.CameraOn == cameraOn)
                return Current(call);

            call.Participants[userId] = participant with { CameraOn = cameraOn };
            return Changed(call);
        }
    }

    public CallSignalRoute GetSignalTarget(Guid callId, int userId, string connectionId,
        Guid senderParticipationId, int targetUserId, Guid targetParticipationId)
    {
        lock (_gate)
        {
            var call = Find(callId, userId);
            RequireOwner(call, userId, connectionId);
            if (call.ExpiresAt != null || userId == targetUserId ||
                call.Participants[userId].ParticipationId != senderParticipationId ||
                !call.Participants.TryGetValue(targetUserId, out var target) ||
                target.ConnectionId == null || target.ParticipationId != targetParticipationId)
                throw new HubException("signal_target_unavailable");

            return new(call.ChatId, target.ConnectionId, call.Revision);
        }
    }

    public IReadOnlyList<CallChange> Disconnect(int userId, string connectionId)
    {
        lock (_gate)
        {
            return _calls.Values.Where(call => OwnsConnection(call, userId, connectionId))
                .ToArray()
                .Select(call => Disconnect(call, userId))
                .ToArray();
        }
    }

    private CallChange Disconnect(Session call, int userId)
    {
        var participant = call.Participants[userId];
        if (call.ExpiresAt != null || participant.ResumeKey == null)
            return RemoveParticipant(call, userId, "disconnected");

        call.Participants[userId] = participant with
        {
            ConnectionId = null,
            ReconnectDeadline = clock.GetUtcNow() + ReconnectGrace
        };
        return Changed(call);
    }

    public IReadOnlyList<CallChange> ExpireCalls()
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            var changes = new List<CallChange>();
            foreach (var call in _calls.Values.ToArray())
            {
                if (IsExpired(call))
                {
                    changes.Add(End(call, "unanswered"));
                    continue;
                }

                var expired = call.Participants.Where(p => p.Value.ReconnectDeadline <= now).Select(p => p.Key).ToArray();
                foreach (var userId in expired)
                {
                    changes.Add(RemoveParticipant(call, userId, "disconnected"));
                    if (call.Kind == ChatType.Direct) break;
                }
            }
            return changes;
        }
    }

    private bool IsExpired(Session call) => call.ExpiresAt is { } deadline && deadline <= clock.GetUtcNow();

    private Session Find(Guid callId, int userId)
    {
        if (!_calls.TryGetValue(callId, out var call) || !call.Audience.Contains(userId) || IsExpired(call))
            throw new HubException("call_unavailable");

        return call;
    }

    private void EnsureAvailable(int userId, Guid? exceptCallId = null)
    {
        if (_calls.Values.Any(call => call.Id != exceptCallId && !IsExpired(call) &&
            (call.Participants.ContainsKey(userId) ||
             (call.ExpiresAt != null && call.Audience.Contains(userId)))))
            throw new HubException("user_busy");
    }

    private static bool OwnsConnection(Session call, int userId, string connectionId) =>
        call.Participants.TryGetValue(userId, out var participant) && participant.ConnectionId == connectionId;

    private static void RequireOwner(Session call, int userId, string connectionId)
    {
        if (!OwnsConnection(call, userId, connectionId))
            throw new HubException("call_connection_required");
    }

    private CallChange RemoveParticipant(Session call, int userId, string reason)
    {
        if (call.Kind == ChatType.Direct || call.Participants.Count == 1)
            return End(call, reason, userId);

        call.Participants.Remove(userId);
        return Changed(call);
    }

    private CallChange End(Session call, string reason, int? endedBy = null)
    {
        _calls.Remove(call.Id);
        call.Participants.Clear();
        call.Revision = ++_revision;
        var snapshot = Snapshot(call, reason);
        if (endedBy is { } sender && call.ConnectedTimestamp is { } connectedAt)
            return new(snapshot, call.Audience, sender, (int)clock.GetElapsedTime(connectedAt).TotalSeconds);

        return new(snapshot, call.Audience);
    }

    private CallChange Changed(Session call)
    {
        call.Revision = ++_revision;
        return Current(call);
    }

    private static CallChange Current(Session call) => new(Snapshot(call), call.Audience);

    private static CallSnapshot Snapshot(Session call, string? endReason = null) =>
        new(call.Id, call.ChatId, call.Kind == ChatType.Direct ? "direct" : "group",
            call.Media == CallMedia.Video ? "video" : "audio", call.CallerId,
            endReason != null ? "ended" : call.ExpiresAt != null ? "ringing" : "active",
            endReason, call.Revision, endReason == null ? call.ExpiresAt : null,
            call.Participants.Select(p => new CallParticipant(p.Key, p.Value.Muted, p.Value.ParticipationId, p.Value.ConnectionId == null, p.Value.CameraOn)).ToArray());
}

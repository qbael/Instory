using System.Globalization;
using System.Text.Json;
using Instory.API.DTOs.ChatDtos;
using Instory.API.Models;
using Instory.API.Models.Enums;
using Instory.API.Repositories;
using Instory.API.Services.impl;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Instory.API.Hubs;

[Authorize]
public sealed class CallHub(CallSessionStore calls, IChatRepository chats, CallEvents events, CallIceServers iceServers, IOptions<AudioCallOptions> options) : Hub
{
    private int UserId => int.TryParse(Context.UserIdentifier, out var userId) && userId > 0
        ? userId
        : throw new HubException("authentication_required");

    public IReadOnlyList<CallIceServer> GetIceServers() => iceServers.ForUser(UserId);

    public bool GetVideoEnabled() => options.Value.VideoEnabled;

    public CallSnapshot? GetIncomingCall() => calls.GetIncoming(UserId);

    private void RequireVideoEnabled()
    {
        if (!options.Value.VideoEnabled)
            throw new HubException("video_disabled");
    }

    public async Task<CallSnapshot?> GetCall(int chatId)
    {
        var userId = UserId;
        if (!await chats.IsParticipantAsync(chatId, userId))
            throw new HubException("not_a_chat_member");

        return calls.Get(chatId, userId);
    }

    public Task<CallSnapshot> StartCall(int chatId, Guid? resumeKey) =>
        Start(chatId, resumeKey, CallMedia.Audio);

    public Task<CallSnapshot> StartVideoCall(int chatId, Guid resumeKey)
    {
        RequireVideoEnabled();
        return Start(chatId, resumeKey, CallMedia.Video);
    }

    private async Task<CallSnapshot> Start(int chatId, Guid? resumeKey, CallMedia media)
    {
        var userId = UserId;
        if (!await chats.IsParticipantAsync(chatId, userId))
            throw new HubException("not_a_chat_member");

        var chat = await chats.GetByIdAsync(chatId) ?? throw new HubException("chat_unavailable");
        var audience = (await chats.GetParticipantIdsAsync(chatId)).ToArray();
        return await events.Publish(calls.Start(chatId, chat.Type, audience, userId, Context.ConnectionId, resumeKey, media));
    }

    public Task<CallSnapshot> JoinCall(Guid callId, Guid? resumeKey) =>
        events.Publish(calls.Join(callId, UserId, Context.ConnectionId, resumeKey));

    public Task<CallSnapshot> JoinVideoCall(Guid callId, bool cameraOn, Guid resumeKey)
    {
        RequireVideoEnabled();
        return events.Publish(calls.JoinVideo(callId, UserId, Context.ConnectionId, cameraOn, resumeKey));
    }

    public Task<CallSnapshot> ResumeGroupCall(Guid callId, Guid resumeKey) =>
        events.Publish(calls.ResumeGroup(callId, UserId, Context.ConnectionId, resumeKey));

    public Task<CallSnapshot> ResumeDirectCall(Guid callId, Guid resumeKey) =>
        events.Publish(calls.ResumeDirect(callId, UserId, Context.ConnectionId, resumeKey));

    public void ConfirmConnected(Guid callId, Guid participationId) =>
        calls.ConfirmConnected(callId, UserId, Context.ConnectionId, participationId);

    public Task<CallSnapshot> DeclineCall(Guid callId) =>
        events.Publish(calls.Decline(callId, UserId));

    public Task<CallSnapshot> LeaveCall(Guid callId) =>
        events.Publish(calls.Leave(callId, UserId, Context.ConnectionId));

    public Task<CallSnapshot> SetMuted(Guid callId, bool muted) =>
        events.Publish(calls.SetMuted(callId, UserId, Context.ConnectionId, muted));

    public Task<CallSnapshot> SetCamera(Guid callId, bool cameraOn)
    {
        RequireVideoEnabled();
        return events.Publish(calls.SetCamera(callId, UserId, Context.ConnectionId, cameraOn));
    }

    public Task SendSignal(Guid callId, Guid senderParticipationId, int targetUserId,
        Guid targetParticipationId, string kind, JsonElement payload)
    {
        if (kind is not ("offer" or "answer" or "ice" or "restart") || payload.ValueKind != JsonValueKind.Object)
            throw new HubException("invalid_call_signal");

        var userId = UserId;
        var target = calls.GetSignalTarget(callId, userId, Context.ConnectionId, senderParticipationId, targetUserId, targetParticipationId);
        return Clients.Client(target.ConnectionId).SendAsync("CallSignal", new
        {
            callId,
            target.ChatId,
            target.Revision,
            senderId = userId,
            senderParticipationId,
            targetParticipationId,
            kind,
            payload
        });
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (int.TryParse(Context.UserIdentifier, out var userId))
        {
            foreach (var change in calls.Disconnect(userId, Context.ConnectionId))
                await events.Publish(change);
        }

        await base.OnDisconnectedAsync(exception);
    }
}

public sealed class CallEvents(IHubContext<CallHub> hub, CallHistory history, ILogger<CallEvents> logger)
{
    public async Task<CallSnapshot> Publish(CallChange change)
    {
        var recipients = change.Audience.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
        var notify = PublishState(change.Snapshot, recipients);
        if (change.SummarySenderId is { } senderId && change.DurationSeconds is { } duration)
            await history.Record(change.Snapshot, senderId, duration, recipients);
        await notify;
        return change.Snapshot;
    }

    private async Task PublishState(CallSnapshot snapshot, string[] recipients)
    {
        try
        {
            await hub.Clients.Users(recipients).SendAsync("CallUpdated", snapshot);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not broadcast call state {CallId}", snapshot.CallId);
        }
    }
}

public sealed class ExpireCallsWorker(CallSessionStore calls, CallEvents events, CallHistory history) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var change in calls.ExpireCalls())
                await events.Publish(change);
            await history.RetryPending();
        }
    }
}

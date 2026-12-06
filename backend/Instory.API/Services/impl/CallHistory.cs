using System.Collections.Concurrent;
using Instory.API.Data;
using Instory.API.DTOs.ChatDtos;
using Instory.API.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Instory.API.Services.impl;

public sealed class CallHistory(IServiceScopeFactory scopes, IHubContext<ChatHub> chatHub, TimeProvider clock,
    ILogger<CallHistory> logger)
{
    private const int MaxRetries = 5;
    private readonly ConcurrentDictionary<Guid, Pending> _pending = new();
    private sealed record Pending(CallSnapshot Call, int SenderId, int DurationSeconds, string[] Recipients, DateTimeOffset EndedAt,
        DateTimeOffset RetryAt, int Retries = 0);

    public Task Record(CallSnapshot call, int senderId, int durationSeconds, string[] recipients)
    {
        var now = clock.GetUtcNow();
        return Write(new(call, senderId, durationSeconds, recipients, now, now));
    }

    public async Task RetryPending()
    {
        var now = clock.GetUtcNow();
        foreach (var (id, item) in _pending)
        {
            if (item.RetryAt <= now && _pending.TryRemove(id, out var pending))
                await Write(pending);
        }
    }

    private async Task Write(Pending item)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<InstoryDbContext>();
            var call = item.Call;
            var content = call.Media == "video" ? "Cuộc gọi video đã kết thúc" : "Cuộc gọi thoại đã kết thúc";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO messages (chat_id, sender_id, content, is_call_summary, call_id, call_duration_seconds, created_at)
                VALUES ({call.ChatId}, {item.SenderId}, {content}, TRUE, {call.CallId}, {item.DurationSeconds}, {item.EndedAt.UtcDateTime})
                ON CONFLICT (call_id) DO NOTHING
                """);
            var message = await db.Messages.AsNoTracking().SingleAsync(m => m.CallId == call.CallId);
            await chatHub.Clients.Groups(item.Recipients).SendAsync("ReceiveMessage", new
            {
                message.Id,
                message.ChatId,
                message.SenderId,
                message.Content,
                message.IsCallSummary,
                message.CallDurationSeconds,
                message.CreatedAt
            });
        }
        catch (Exception exception)
        {
            if (item.Retries >= MaxRetries)
            {
                logger.LogError(exception, "Could not complete call history delivery for call {CallId}", item.Call.CallId);
                return;
            }

            logger.LogWarning(exception, "Retrying call history delivery for call {CallId}", item.Call.CallId);
            _pending[item.Call.CallId] = item with
            {
                RetryAt = clock.GetUtcNow().AddSeconds(2 << item.Retries),
                Retries = item.Retries + 1
            };
        }
    }
}

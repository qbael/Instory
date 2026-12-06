namespace Instory.API.DTOs.ChatDtos;

public record CallParticipant(int UserId, bool Muted, Guid ParticipationId, bool Reconnecting, bool CameraOn);

public record CallSnapshot(Guid CallId, int ChatId, string Kind, string Media, int CallerId,
    string Status, string? EndReason, long Revision, DateTimeOffset? RingExpiresAt,
    IReadOnlyList<CallParticipant> Participants);

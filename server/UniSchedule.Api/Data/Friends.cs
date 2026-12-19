namespace UniSchedule.Api.Data;

/// <summary>Opt-in, independent of semester enrollment and existing group display names.</summary>
public class FriendProfile
{
    public int StudentId { get; set; }
    public string Alias { get; set; } = "";
    public DateTimeOffset? PausedUntil { get; set; }
    public string? InviteHash { get; set; }
    public DateTimeOffset? InviteExpiresAt { get; set; }
    public CampusStatus? CampusStatus { get; set; }
}

/// <summary>One explicit, temporary choice per profile. Replacing it keeps no history.</summary>
public class CampusStatus
{
    public int StudentId { get; set; }
    public string Kind { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>One row per pair. For a block the sender is always the blocker.
/// Each nickname belongs exclusively to the side that set it.</summary>
public class FriendLink
{
    public int Id { get; set; }
    public int SenderId { get; set; }
    public int RecipientId { get; set; }
    public string State { get; set; } = "pending";
    public string? SenderNickname { get; set; }
    public string? RecipientNickname { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

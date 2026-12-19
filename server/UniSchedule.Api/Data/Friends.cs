namespace UniSchedule.Api.Data;

/// <summary>Opt-in, independent of semester enrollment and existing group display names.</summary>
public class FriendProfile
{
    public int StudentId { get; set; }
    public string Alias { get; set; } = "";
    public DateTimeOffset? PausedUntil { get; set; }
    public string? InviteHash { get; set; }
    public DateTimeOffset? InviteExpiresAt { get; set; }
    public ReusableInvite? ReusableInvite { get; set; }
    public CampusStatus? CampusStatus { get; set; }
    public List<CampusShare> CampusShares { get; set; } = [];
}

/// <summary>Only a reusable invitation can be reopened by its owner. Both modes use the profile's hash and expiry.</summary>
public class ReusableInvite
{
    public int StudentId { get; set; }
    public string ProtectedToken { get; set; } = "";
    public FriendProfile Profile { get; set; } = null!;
}

/// <summary>One request per person per link, even after a decline. Deleted with the invitation.</summary>
public class FriendInviteUse
{
    public int OwnerId { get; set; }
    public int RequesterId { get; set; }
}

/// <summary>A temporary status for all approved friends.</summary>
public class CampusStatus
{
    public int StudentId { get; set; }
    public string Kind { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>Selected-only statuses live exclusively on the chosen friendships. Deleting the last
/// share ends the status, and reconnecting creates a new link without access.</summary>
public class CampusShare
{
    public int StudentId { get; set; }
    public int FriendLinkId { get; set; }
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

using PersonalPortfolioTracker.Common.Entity;

namespace PersonalPortfolioTracker.Data.Entities;

public partial class Investors : BaseAuditableEntity
{
    public string FullName { get; set; } = null!;

    public string Email { get; set; } = null!;

    public string? HashPassword { get; set; }

    public DateTime? LastLoginAt { get; set; }

    public bool IsActivated { get; set; }

    public string? Note { get; set; }

    public bool IsAdmin { get; set; } = false;
    public string? GoogleSubject { get; set; }
    public byte[]? MfaSecret { get; set; }
    public long? MfaLastStep { get; set; }
    public Guid? MfaRevision { get; set; }
    public string? MfaChallengeHash { get; set; }
    public DateTimeOffset? MfaChallengeExpiresAt { get; set; }
    public int MfaAttempts { get; set; }
    public DateTimeOffset? MfaLockedUntil { get; set; }
    public byte[] AuthVersion { get; set; } = null!;

    public virtual ICollection<Accounts> Accounts { get; set; } = new List<Accounts>();

    public virtual ICollection<AuditLogs> AuditLogs { get; set; } = new List<AuditLogs>();
}

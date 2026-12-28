using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ZeroSrv.Web.Data;

public enum UserRole { Viewer, Operator, Admin }

public sealed class AppUser : IdentityUser
{
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Set after an administrator chose the password; nothing else works until it is replaced.</summary>
    public bool MustChangePassword { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastSignInAt { get; set; }

    /// <summary>Sees only <see cref="Networks"/>. Has no effect on administrators.</summary>
    public bool IsLimited { get; set; }
    public List<UserNetwork> Networks { get; init; } = [];

    /// <summary>Needs <see cref="Networks"/> to be loaded; without them a limited user has access to nothing.</summary>
    public bool CanAccess(string networkId) =>
        Role == UserRole.Admin || !IsLimited || Networks.Exists(n => n.NetworkId == networkId);
}

/// <summary>A network that a limited user may use.</summary>
[PrimaryKey(nameof(UserId), nameof(NetworkId))]
public sealed class UserNetwork
{
    public required string UserId { get; init; }

    [System.ComponentModel.DataAnnotations.MaxLength(16)]
    public required string NetworkId { get; init; }
}

[PrimaryKey(nameof(NetworkId), nameof(MemberId))]
public sealed class BannedMember
{
    [System.ComponentModel.DataAnnotations.MaxLength(16)]
    public required string NetworkId { get; init; }

    [System.ComponentModel.DataAnnotations.MaxLength(10)]
    public required string MemberId { get; init; }
}

/// <summary>The rule text as it was written; the controller keeps only the compiled form.</summary>
public sealed class NetworkRuleText
{
    [System.ComponentModel.DataAnnotations.Key, System.ComponentModel.DataAnnotations.MaxLength(16)]
    public required string NetworkId { get; init; }

    public required string Text { get; set; }
}

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityUserContext<AppUser>(options)
{
    public DbSet<NetworkRuleText> RuleTexts => Set<NetworkRuleText>();
    public DbSet<BannedMember> Bans => Set<BannedMember>();
    public DbSet<UserNetwork> UserNetworks => Set<UserNetwork>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<AppUser>().Property(u => u.Role).HasConversion<string>().HasMaxLength(16);
        builder.Entity<AppUser>().HasMany(u => u.Networks).WithOne().HasForeignKey(n => n.UserId);
    }
}

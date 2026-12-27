using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

/// <summary>Adds the app's columns to Identity's user table (AspNetUsers keeps Identity's own mapping).</summary>
public sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        builder.Property(u => u.Id).ValueGeneratedNever();
        builder.Property(u => u.Name).IsRequired().HasMaxLength(AppUser.NameMaxLength);
        builder.Property(u => u.CreatedUtc).IsRequired();
        builder.Property(u => u.TodayShowsEverybody).IsRequired();

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(u => u.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(u => u.AccountId);
    }
}

/// <summary>
/// The two roles, seeded as data with fixed ids and stamps so the migration never changes on its own.
/// </summary>
public sealed class RoleConfiguration : IEntityTypeConfiguration<IdentityRole<Guid>>
{
    public static readonly Guid OwnerRoleId = new("0193f5a0-0000-7000-8000-000000000001");
    public static readonly Guid MemberRoleId = new("0193f5a0-0000-7000-8000-000000000002");

    public void Configure(EntityTypeBuilder<IdentityRole<Guid>> builder) =>
        builder.HasData(
            new IdentityRole<Guid>
            {
                Id = OwnerRoleId,
                Name = UserRoles.Owner,
                NormalizedName = "OWNER",
                ConcurrencyStamp = "b1c4c1f0-owner-role",
            },
            new IdentityRole<Guid>
            {
                Id = MemberRoleId,
                Name = UserRoles.Member,
                NormalizedName = "MEMBER",
                ConcurrencyStamp = "b1c4c1f0-member-role",
            });
}

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.TokenHash).IsRequired().HasMaxLength(RefreshTokenHasher.HashLength).IsFixedLength();
        builder.Property(t => t.ExpiresUtc).IsRequired();

        // Two requests rotating the same token: the second update finds RevokedUtc already set and fails,
        // which the service treats as reuse.
        builder.Property(t => t.RevokedUtc).IsConcurrencyToken();
        builder.Ignore(t => t.IsRevoked);

        builder.HasIndex(t => t.TokenHash).IsUnique();
        builder.HasIndex(t => t.UserId);

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<RefreshToken>()
            .WithMany()
            .HasForeignKey(t => t.ReplacedByTokenId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

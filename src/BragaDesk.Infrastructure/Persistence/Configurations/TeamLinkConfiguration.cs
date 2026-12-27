using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

public sealed class TeamLinkConfiguration : IEntityTypeConfiguration<TeamLink>
{
    private const int RoleMaxLength = 20;

    public void Configure(EntityTypeBuilder<TeamLink> builder)
    {
        builder.ToTable("TeamLinks");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Email).IsRequired().HasMaxLength(FieldLengths.Email);
        builder.Property(l => l.Role).IsRequired().HasMaxLength(RoleMaxLength);
        builder.Property(l => l.TokenHash).IsRequired().HasMaxLength(TeamLink.TokenHashLength).IsFixedLength();

        // Two people opening the same link: whoever saves second finds it used (the lock on the team comes first, see TeamAdmin).
        builder.Property(l => l.UsedUtc).IsConcurrencyToken();
        builder.Ignore(l => l.IsPending);

        builder.HasIndex(l => l.TokenHash).IsUnique();
        builder.HasIndex(l => l.AccountId);

        builder.HasOne<Account>().WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(l => l.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

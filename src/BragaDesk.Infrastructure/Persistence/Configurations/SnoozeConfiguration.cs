using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

public sealed class SnoozeConfiguration : IEntityTypeConfiguration<Snooze>
{
    public void Configure(EntityTypeBuilder<Snooze> builder)
    {
        builder.ToTable("Snoozes", t => t.HasCheckConstraint("CK_Snoozes_OneSubject", "(\"CompanyId\" IS NULL) <> (\"PersonId\" IS NULL)"));
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(s => s.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(s => s.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Person>()
            .WithMany()
            .HasForeignKey(s => s.PersonId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Restrict);

        // One per user and company or person; "not known" counts as one user.
        builder.HasIndex(s => new { s.CompanyId, s.UserId }).IsUnique().AreNullsDistinct(false).HasFilter("\"CompanyId\" IS NOT NULL");
        builder.HasIndex(s => new { s.PersonId, s.UserId }).IsUnique().AreNullsDistinct(false).HasFilter("\"PersonId\" IS NOT NULL");
        builder.HasIndex(s => new { s.AccountId, s.UntilOn });
    }
}

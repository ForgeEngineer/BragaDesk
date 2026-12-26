using BragaDesk.Domain.Entities;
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

        // One per company or person. NULLs are distinct in a unique index, so each covers only its own kind.
        builder.HasIndex(s => s.CompanyId).IsUnique();
        builder.HasIndex(s => s.PersonId).IsUnique();
        builder.HasIndex(s => new { s.AccountId, s.UntilOn });
    }
}

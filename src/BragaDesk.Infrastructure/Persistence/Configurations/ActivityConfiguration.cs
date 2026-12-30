using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

public sealed class ActivityConfiguration : IEntityTypeConfiguration<Activity>
{
    public void Configure(EntityTypeBuilder<Activity> builder)
    {
        builder.ToTable("Activities", t => t.HasCheckConstraint(
            "CK_Activities_HasLink",
            "\"CompanyId\" IS NOT NULL OR \"PersonId\" IS NOT NULL OR \"DealId\" IS NOT NULL"));
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Type).IsRequired();
        builder.Property(a => a.Direction).IsRequired();
        builder.Property(a => a.OccurredUtc).IsRequired();
        builder.Property(a => a.IsImported).IsRequired();
        builder.Property(a => a.Summary).IsRequired().HasMaxLength(Activity.SummaryMaxLength);

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(a => a.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(a => a.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Person>()
            .WithMany()
            .HasForeignKey(a => a.PersonId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Deal>()
            .WithMany()
            .HasForeignKey(a => a.DealId)
            .OnDelete(DeleteBehavior.Restrict);

        // Restrict, as everywhere below for a user: the database refuses to lose who did it.
        builder.HasOne<AppUser>().WithMany().HasForeignKey(a => a.ByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(a => a.NoReplyNeededByUserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(a => new { a.AccountId, a.OccurredUtc });
    }
}

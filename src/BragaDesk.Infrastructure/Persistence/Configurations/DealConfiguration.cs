using BragaDesk.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

public sealed class DealConfiguration : IEntityTypeConfiguration<Deal>
{
    public void Configure(EntityTypeBuilder<Deal> builder)
    {
        builder.ToTable("Deals", t =>
        {
            // Defence in depth behind the domain guards.
            t.HasCheckConstraint("CK_Deals_HasLink", "\"CompanyId\" IS NOT NULL OR \"PersonId\" IS NOT NULL");
            t.HasCheckConstraint("CK_Deals_Value_NotNegative", "\"Value\" IS NULL OR \"Value\" >= 0");
        });
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Title).IsRequired().HasMaxLength(Deal.TitleMaxLength);
        builder.Property(d => d.Stage).IsRequired();
        builder.Property(d => d.Value).HasPrecision(18, 2);
        builder.Property(d => d.ProposalUrl).HasMaxLength(Deal.ProposalUrlMaxLength);
        builder.Property(d => d.LostReason).HasMaxLength(Deal.LostReasonMaxLength);
        builder.Ignore(d => d.IsOpen);

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(d => d.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(d => d.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Person>()
            .WithMany()
            .HasForeignKey(d => d.PersonId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(d => new { d.AccountId, d.Stage });
    }
}

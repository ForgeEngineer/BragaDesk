using BragaDesk.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

public sealed class AiUsageConfiguration : IEntityTypeConfiguration<AiUsage>
{
    public void Configure(EntityTypeBuilder<AiUsage> builder)
    {
        builder.ToTable("AiUsages");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).ValueGeneratedNever();
        builder.Property(u => u.Model).IsRequired().HasMaxLength(AiUsage.ModelMaxLength);

        // A call can cost a hundredth of a cent, so whole cents would lose most of it.
        builder.Property(u => u.CostUsd).HasPrecision(14, 8);

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(u => u.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(u => new { u.AccountId, u.OccurredUtc });
    }
}

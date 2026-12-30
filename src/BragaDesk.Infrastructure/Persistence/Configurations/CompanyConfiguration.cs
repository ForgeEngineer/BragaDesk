using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Messages;
using BragaDesk.Domain.Places;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence.Conversions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

public sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> builder)
    {
        builder.ToTable("Companies");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Name).IsRequired().HasMaxLength(Company.NameMaxLength);
        builder.Property(c => c.Website).HasMaxLength(FieldLengths.Url);
        builder.Property(c => c.Phone).HasMaxLength(FieldLengths.Phone);
        builder.Property(c => c.Email).HasMaxLength(FieldLengths.Email);
        builder.Property(c => c.Industry).HasMaxLength(FieldLengths.ShortText);
        builder.Property(c => c.City).HasMaxLength(FieldLengths.ShortText);
        builder.Property(c => c.State).HasMaxLength(Company.StateMaxLength);
        builder.Property(c => c.ZipCode).HasMaxLength(ZipCodes.MaxLength);
        builder.Property(c => c.Source).IsRequired();
        builder.Property(c => c.Status).IsRequired();
        builder.Property(c => c.DoNotContact).IsRequired();
        builder.Property(c => c.Observation).HasMaxLength(ObservationRules.MaxLength);
        builder.Property(c => c.ObservationUsedWith).HasMaxLength(FieldLengths.Name);
        builder.Property(c => c.Tags).HasTagsConversion();

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(c => c.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<AppUser>().WithMany().HasForeignKey(c => c.InChargeUserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(c => new { c.AccountId, c.Name });
        builder.HasIndex(c => new { c.AccountId, c.Website });
    }
}

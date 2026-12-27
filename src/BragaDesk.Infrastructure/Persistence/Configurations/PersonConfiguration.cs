using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Messages;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence.Conversions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

public sealed class PersonConfiguration : IEntityTypeConfiguration<Person>
{
    public const string PrimaryContactIndex = "UX_People_CompanyId_PrimaryContact";

    public void Configure(EntityTypeBuilder<Person> builder)
    {
        builder.ToTable("People");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Name).IsRequired().HasMaxLength(Person.NameMaxLength);
        builder.Property(p => p.Title).HasMaxLength(FieldLengths.Title);
        builder.Property(p => p.Email).HasMaxLength(FieldLengths.Email);
        builder.Property(p => p.Phone).HasMaxLength(FieldLengths.Phone);
        builder.Property(p => p.LinkedInUrl).HasMaxLength(FieldLengths.Url);
        builder.Property(p => p.Status).IsRequired();
        builder.Property(p => p.Source).IsRequired();
        builder.Property(p => p.DoNotContact).IsRequired();
        builder.Property(p => p.IsPrimaryContact).IsRequired();
        builder.Property(p => p.Observation).HasMaxLength(ObservationRules.MaxLength);
        builder.Property(p => p.ObservationUsedWith).HasMaxLength(FieldLengths.Name);
        builder.Property(p => p.Tags).HasTagsConversion();

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(p => p.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(p => p.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<AppUser>().WithMany().HasForeignKey(p => p.InChargeUserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => new { p.AccountId, p.Name });

        // The plain foreign-key index, declared because the partial one below would otherwise replace it.
        builder.HasIndex(p => p.CompanyId);

        // At most one non-deleted primary contact per company.
        builder.HasIndex(p => p.CompanyId, PrimaryContactIndex)
            .IsUnique()
            .HasFilter("\"IsPrimaryContact\" AND NOT \"IsDeleted\"");
    }
}

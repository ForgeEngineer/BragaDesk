using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Persistence.Conversions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

public sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("Accounts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Name).IsRequired().HasMaxLength(Account.NameMaxLength);
        builder.Property(a => a.Modules).IsRequired();
        builder.Property(a => a.TimeZoneId).IsRequired().HasMaxLength(AccountDefaults.TimeZoneIdMaxLength);
        builder.Property(a => a.FollowUpCadenceDays).IsRequired();
        builder.Property(a => a.FollowUpMaxAttempts).IsRequired();
        builder.Property(a => a.StaleDealDays).IsRequired();
        builder.Property(a => a.DailyNewContacts).IsRequired();
        builder.Property(a => a.FocusTags).HasTagsConversion();
        builder.Property(a => a.NewContactsNearestFirst).IsRequired();
        builder.Property(a => a.StartingPlace).HasMaxLength(AccountDefaults.StartingPlaceMaxLength);
        builder.Property(a => a.PostalAddress).HasMaxLength(Account.PostalAddressMaxLength);
        builder.Property(a => a.AiEnabled).IsRequired();
        builder.Property(a => a.AiDailyCapUsd).HasPrecision(8, 2);
        builder.Property(a => a.AiMonthlyCapUsd).HasPrecision(8, 2);
        builder.Property(a => a.AboutMyWork).HasMaxLength(AccountDefaults.AboutMyWorkMaxLength);
        builder.Property(a => a.WhatWeDo).HasMaxLength(AccountDefaults.WhatWeDoMaxLength);
        builder.Property(a => a.Website).HasMaxLength(FieldLengths.Url);
        builder.Property(a => a.OptOutSentence).IsRequired().HasMaxLength(AccountDefaults.OptOutSentenceMaxLength);
        builder.Property(a => a.NeverUseWords).HasTagsConversion();

        // Null everywhere but in the demo, so elsewhere this index is empty.
        builder.HasIndex(a => a.EndsUtc).HasFilter("\"EndsUtc\" IS NOT NULL");
    }
}

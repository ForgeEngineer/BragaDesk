using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence.Conversions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

public sealed class MailPositionConfiguration : IEntityTypeConfiguration<MailPosition>
{
    public void Configure(EntityTypeBuilder<MailPosition> builder)
    {
        builder.ToTable("MailPositions");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasOne<Account>().WithMany().HasForeignKey(p => p.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Mailbox>().WithMany().HasForeignKey(p => p.MailboxId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.AccountId);
        builder.HasIndex(p => new { p.MailboxId, p.Folder }).IsUnique();
    }
}

public sealed class ReceivedEmailConfiguration : IEntityTypeConfiguration<ReceivedEmail>
{
    public void Configure(EntityTypeBuilder<ReceivedEmail> builder)
    {
        builder.ToTable("ReceivedEmails");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.MessageKey).IsRequired().HasMaxLength(ReceivedEmail.KeyMaxLength);
        builder.Property(r => r.FromName).HasMaxLength(FieldLengths.Name);
        builder.Property(r => r.FromAddress).HasMaxLength(FieldLengths.Email);
        builder.Property(r => r.Subject).IsRequired().HasMaxLength(ReceivedEmail.SubjectMaxLength);
        builder.Property(r => r.References).HasMaxLength(ReceivedEmail.ReferencesMaxLength);
        builder.Property(r => r.NewText).IsRequired().HasMaxLength(ReceivedEmail.TextMaxLength);
        builder.Property(r => r.EarlierText).HasMaxLength(ReceivedEmail.TextMaxLength);
        builder.Property(r => r.Files).HasTagsConversion();
        builder.Property(r => r.ClosedTaskIds).IsRequired();
        builder.Ignore(r => r.CanUndoOptOut);

        builder.HasOne<Account>().WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Company>().WithMany().HasForeignKey(r => r.CompanyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Person>().WithMany().HasForeignKey(r => r.PersonId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SentEmail>().WithMany().HasForeignKey(r => r.SentEmailId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Activity>().WithMany().HasForeignKey(r => r.ActivityId).OnDelete(DeleteBehavior.Restrict);

        // The last word on "the same message is saved once", whatever two checks do at the same moment.
        builder.HasIndex(r => new { r.UserId, r.MessageKey }).IsUnique();
        builder.HasIndex(r => r.ActivityId).IsUnique();

        // Asked every few seconds: the few that are new or wait for an answer.
        builder.HasIndex(r => r.UserId).HasFilter("\"SeenUtc\" IS NULL OR \"Question\" IS NOT NULL").HasDatabaseName("IX_ReceivedEmails_News");
    }
}

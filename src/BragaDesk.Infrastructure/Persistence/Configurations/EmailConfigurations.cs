using BragaDesk.Domain.Common;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BragaDesk.Infrastructure.Persistence.Configurations;

public sealed class MailboxConfiguration : IEntityTypeConfiguration<Mailbox>
{
    public void Configure(EntityTypeBuilder<Mailbox> builder)
    {
        builder.ToTable("Mailboxes");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.FromName).IsRequired().HasMaxLength(FieldLengths.Name);
        builder.Property(m => m.EmailAddress).IsRequired().HasMaxLength(FieldLengths.Email);
        builder.Property(m => m.Username).IsRequired().HasMaxLength(Mailbox.UsernameMaxLength);
        builder.Property(m => m.ProtectedPassword).HasMaxLength(Mailbox.ProtectedPasswordMaxLength);
        builder.Property(m => m.SmtpHost).IsRequired().HasMaxLength(MailServers.HostMaxLength);
        builder.Property(m => m.ImapHost).HasMaxLength(MailServers.HostMaxLength);

        builder.HasOne<Account>().WithMany().HasForeignKey(m => m.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Restrict);

        builder.Ignore(m => m.ReadsReplies);
        builder.HasIndex(m => m.AccountId);
        builder.HasIndex(m => m.UserId).IsUnique();
    }
}

public sealed class SentEmailConfiguration : IEntityTypeConfiguration<SentEmail>
{
    public void Configure(EntityTypeBuilder<SentEmail> builder)
    {
        builder.ToTable("SentEmails");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.FromName).IsRequired().HasMaxLength(FieldLengths.Name);
        builder.Property(e => e.FromAddress).IsRequired().HasMaxLength(FieldLengths.Email);
        builder.Property(e => e.ToName).IsRequired().HasMaxLength(FieldLengths.Name);
        builder.Property(e => e.ToAddress).IsRequired().HasMaxLength(FieldLengths.Email);
        builder.Property(e => e.Subject).IsRequired().HasMaxLength(SentEmail.SubjectMaxLength);
        builder.Property(e => e.Body).IsRequired().HasMaxLength(SentEmail.BodyMaxLength);
        builder.Property(e => e.Footer).HasMaxLength(SentEmail.FooterMaxLength);
        builder.Property(e => e.MessageId).IsRequired().HasMaxLength(SentEmail.MessageIdMaxLength);
        builder.Property(e => e.ServerMessageId).HasMaxLength(SentEmail.MessageIdMaxLength);
        builder.Ignore(e => e.Text);
        builder.HasOne<ReceivedEmail>().WithMany().HasForeignKey(e => e.AnswersId).OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Account>().WithMany().HasForeignKey(e => e.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Person>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Activity>().WithMany().HasForeignKey(e => e.ActivityId).OnDelete(DeleteBehavior.Restrict);

        // The last word on "the same key never sends twice": the email is saved before it is sent, and this refuses a second one.
        builder.HasIndex(e => new { e.UserId, e.Key }).IsUnique();
        builder.HasIndex(e => new { e.UserId, e.StartedUtc });
        builder.HasIndex(e => e.ActivityId).IsUnique();

        // Replies name it. Not unique: a mailbox may be shared by two accounts, and the id inside it already is.
        builder.HasIndex(e => new { e.AccountId, e.MessageId });

        // The few that are not finished, looked for every minute.
        builder.HasIndex(e => e.Status).HasFilter("\"Status\" IN (1, 4)").HasDatabaseName("IX_SentEmails_Unfinished");
    }
}

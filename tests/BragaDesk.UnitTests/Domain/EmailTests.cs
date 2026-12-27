using System.Net;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.UnitTests.Domain;

/// <summary>The rules of sending an email, without a mail server or a database.</summary>
public sealed class EmailTests
{
    private const string NewYork = "America/New_York";
    private static readonly DateTime Now = Utc("2026-07-02T15:00:00Z");

    // ---- Suggested settings ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("made-up@gmail.com", "smtp.gmail.com", 465, "imap.gmail.com", false)]
    [InlineData(" Made-Up@GMAIL.com ", "smtp.gmail.com", 465, "imap.gmail.com", false)]
    [InlineData("made-up@outlook.com", "smtp-mail.outlook.com", 587, "outlook.office365.com", false)]
    [InlineData("made-up@yahoo.com", "smtp.mail.yahoo.com", 465, "imap.mail.yahoo.com", true)]
    [InlineData("made-up@icloud.com", "smtp.mail.me.com", 587, "imap.mail.me.com", true)]
    [InlineData("me@rivera.example", "mail.rivera.example", 465, "mail.rivera.example", true)]
    public void The_usual_servers_are_suggested_from_the_address(string address, string smtp, int port, string imap, bool saveCopy)
    {
        var found = MailServers.Suggest(address)!;

        Assert.Equal((smtp, port, imap, 993, saveCopy), (found.SmtpHost, found.SmtpPort, found.ImapHost, found.ImapPort, found.SaveCopy));
        Assert.True(MailServers.IsServerName(found.SmtpHost) && MailServers.IsServerName(found.ImapHost));
        Assert.Contains(found.SmtpPort, MailServers.SmtpPorts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("me")]
    [InlineData("me@localhost")]
    [InlineData("a@x.example, b@x.example")]
    public void No_address_no_suggestion(string? address) => Assert.Null(MailServers.Suggest(address));

    // ---- Line breaks -------------------------------------------------------------------------------------------------

    public static TheoryData<string> Attacks() =>
        ["x\r\nBcc: a@x.example", "x\nBcc: a@x.example", "x\rBcc: a@x.example", "x\u2028y", "x\u2029y", "x\u0085y", "x\0y", "x\ty", "x\vy", "x\fy"];

    [Theory]
    [MemberData(nameof(Attacks))]
    public void A_line_break_is_refused_in_every_header_field(string attack)
    {
        Assert.True(HeaderText.HasBreak(attack));
        Assert.False(HeaderText.IsAddress($"a@x.example{attack}"));

        // What an email is made of, one field at a time.
        Assert.Throws<DomainException>(() => Email(toName: attack));
        Assert.Throws<DomainException>(() => Email(subject: attack));
        Assert.Throws<DomainException>(() => Email(toAddress: $"a@x.example{attack}"));
        Assert.Throws<DomainException>(() => Box(fromName: attack));
        Assert.Throws<DomainException>(() => Box(address: $"me@x.example{attack}"));
        Assert.Throws<DomainException>(() => Box(username: attack));

        // And at the door.
        var send = new SendEmailCommandValidator();
        var good = new SendEmailCommand(Guid.NewGuid(), Guid.NewGuid(), null, "a@x.example", "Hello", "Hi");
        Assert.True(send.Validate(good).IsValid);
        Assert.False(send.Validate(good with { Subject = attack }).IsValid);
        Assert.False(send.Validate(good with { To = $"a@x.example{attack}" }).IsValid);

        var save = new SaveMailboxCommandValidator(new MailSafety(false));
        var box = Save();
        Assert.True(save.Validate(box).IsValid);
        Assert.False(save.Validate(box with { FromName = attack }).IsValid);
        Assert.False(save.Validate(box with { EmailAddress = $"me@x.example{attack}" }).IsValid);
        Assert.False(save.Validate(box with { Username = attack }).IsValid);
        Assert.False(save.Validate(box with { Password = attack }).IsValid);
        Assert.False(save.Validate(box with { SmtpHost = $"mail.x.example{attack}" }).IsValid);
    }

    [Theory]
    [InlineData("a@x.example, b@x.example")]
    [InlineData("a@x.example;b@x.example")]
    [InlineData("Eve <a@x.example>")]
    [InlineData("a@b@x.example")]
    [InlineData("a b@x.example")]
    [InlineData("a@x")]
    [InlineData("a@-x.example")]
    [InlineData("ñ@x.example")]
    [InlineData("")]
    public void Only_one_plain_address_is_an_address(string text) => Assert.False(HeaderText.IsAddress(text));

    // ---- Placeholders ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Hi {FirstName}", "{FirstName}")]
    [InlineData("Hi! {Observation} Bye {Company}", "{Observation}")]
    [InlineData("Hi {observation}", "{observation}")]
    [InlineData("{}", "{}")]
    [InlineData("Hi Odette", null)]
    [InlineData("a { b", null)]
    [InlineData(null, null)]
    public void Anything_left_in_braces_is_found(string? text, string? expected) => Assert.Equal(expected, EmailRules.UnfilledPlaceholder(text));

    // ---- Footer, recent, limit ---------------------------------------------------------------------------------------

    [Fact]
    public void The_opt_out_line_is_required_until_they_reply()
    {
        Assert.True(EmailRules.IsFooterRequired(hasReplied: false));
        Assert.False(EmailRules.IsFooterRequired(hasReplied: true));
    }

    [Theory]
    [InlineData("2026-07-02T14:00:00Z", "today")]
    [InlineData("2026-07-02T03:59:00Z", "yesterday")] // 11:59 pm the day before in New York
    [InlineData("2026-07-02T04:01:00Z", "today")]
    [InlineData("2026-06-30T15:00:00Z", "2 days ago")]
    [InlineData("2026-06-29T15:00:00Z", "3 days ago")]
    [InlineData("2026-06-28T15:00:00Z", null)]
    public void Recent_is_counted_in_the_accounts_own_days(string last, string? expected)
    {
        Assert.Equal(expected, EmailRules.RecentlyEmailed(Utc(last), Now, NewYork));
        Assert.Null(EmailRules.RecentlyEmailed(null, Now, NewYork));
    }

    [Theory]
    [InlineData("2026-07-02T03:59:59Z", NewYork, "2026-07-01T04:00:00Z")]
    [InlineData("2026-07-02T04:00:00Z", NewYork, "2026-07-02T04:00:00Z")]
    [InlineData("2026-12-02T04:30:00Z", NewYork, "2026-12-01T05:00:00Z")] // winter time
    [InlineData("2026-07-02T14:59:59Z", "Asia/Tokyo", "2026-07-01T15:00:00Z")]
    [InlineData("2026-07-02T15:00:00Z", "Asia/Tokyo", "2026-07-02T15:00:00Z")]
    public void The_daily_limit_starts_again_at_the_accounts_midnight(string now, string zone, string from) =>
        Assert.Equal(Utc(from), EmailRules.LimitCountsFrom(Utc(now), zone));

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void The_daily_limit_is_from_1_to_50(int limit, bool valid) =>
        Assert.Equal(valid, new SaveMailboxCommandValidator(new MailSafety(false)).Validate(Save() with { DailyLimit = limit }).IsValid);

    // ---- Which servers -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.255.0.9")]
    [InlineData("0.0.0.0")]
    [InlineData("10.0.0.1")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("fd12:3456::1")]
    [InlineData("ff02::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::127.0.0.1")]
    [InlineData("64:ff9b::a00:1")]
    [InlineData("2002:a00:1::1")]
    [InlineData("2002:7f00:1::1")]
    public void Private_addresses_are_not_public(string address) => Assert.False(MailServers.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("172.15.0.1")]
    [InlineData("172.32.0.1")]
    [InlineData("192.167.1.1")]
    [InlineData("100.63.0.1")]
    [InlineData("100.128.0.1")]
    [InlineData("2607:f8b0:4004::1")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("64:ff9b::808:808")]
    public void Public_addresses_are_public(string address) => Assert.True(MailServers.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("mail.x.example", 465, true)]
    [InlineData("mail.x.example", 587, true)]
    [InlineData("mail.x.example", 25, false)]
    [InlineData("mail.x.example", 5432, false)]
    [InlineData("localhost", 465, false)]
    [InlineData("db.localhost", 465, false)]
    [InlineData("127.0.0.1", 465, false)]
    [InlineData("[::1]", 465, false)]
    [InlineData("2130706433", 465, false)]
    [InlineData("intranet", 465, false)]
    [InlineData("http://x.example", 465, false)]
    public void Outside_development_only_real_names_and_mail_ports(string host, int port, bool valid)
    {
        var command = Save() with { SmtpHost = host, SmtpPort = port };
        Assert.Equal(valid, new SaveMailboxCommandValidator(new MailSafety(false)).Validate(command).IsValid);

        var incoming = Save() with { ImapHost = host, ImapPort = port == 465 ? 993 : port == 587 ? 143 : port };
        Assert.Equal(valid, new SaveMailboxCommandValidator(new MailSafety(false)).Validate(incoming).IsValid);
    }

    [Fact]
    public void In_development_a_server_on_this_computer_is_allowed() =>
        Assert.True(new SaveMailboxCommandValidator(new MailSafety(true)).Validate(Save() with { SmtpHost = "localhost", SmtpPort = 2525 }).IsValid);

    // ---- The mailbox and the email -----------------------------------------------------------------------------------

    [Fact]
    public void A_password_is_never_reused_for_another_server_or_user()
    {
        var box = Box();
        box.Update("Me", "me@x.example", "me", "mail.x.example", 465, "mail.x.example", 993, true, 20);
        Assert.False(box.IsPasswordFor("me", "mail.x.example", 465, "mail.x.example", 993)); // none saved
        box.SetPassword("encrypted");

        Assert.True(box.IsPasswordFor("me", "MAIL.x.example", 465, "mail.x.example", 993));
        Assert.True(box.IsPasswordFor("me", "mail.x.example", 465, null, null));
        Assert.False(box.IsPasswordFor("other", "mail.x.example", 465, "mail.x.example", 993));
        Assert.False(box.IsPasswordFor("me", "evil.example", 465, "mail.x.example", 993));
        Assert.False(box.IsPasswordFor("me", "mail.x.example", 587, "mail.x.example", 993));
        Assert.False(box.IsPasswordFor("me", "mail.x.example", 465, "evil.example", 993));

        box.Disconnect();
        Assert.Null(box.ProtectedPassword);
    }

    [Fact]
    public void An_accepted_email_is_never_failed_or_unknown_and_is_recorded_once()
    {
        var email = Email();
        email.Accept(Now);
        email.Fail(MailProblem.TryLater, 450);
        email.Lose();
        Assert.Equal(EmailStatus.Sending, email.Status);

        var (activity, task) = email.Record("Odette", mayFollowUp: true);
        Assert.Equal((EmailStatus.Sent, "Sent an email: Hello", ActivityDirection.Outbound), (email.Status, activity!.Summary, activity.Direction));
        Assert.Equal(("Follow up with Odette", true), (task!.Title, task.IsFollowUp));
        Assert.Equal((null, null), email.Record("Odette", mayFollowUp: true));
    }

    [Fact]
    public void A_failed_email_can_never_be_recorded_as_sent_and_an_opt_out_on_the_way_leaves_no_reminder()
    {
        var failed = Email();
        failed.Fail(MailProblem.RecipientRefused, 550);
        Assert.Equal((null, null), failed.Record("Odette", true));
        Assert.Equal(EmailStatus.Failed, failed.Status);

        var (activity, task) = Email().Record("Odette", mayFollowUp: false);
        Assert.NotNull(activity);
        Assert.Null(task);
    }

    [Fact]
    public void The_message_id_is_ours_and_different_every_time()
    {
        var (one, two) = (Email(), Email());
        Assert.Equal($"{one.Id:N}@x.example", one.MessageId);
        Assert.NotEqual(one.MessageId, two.MessageId);
    }

    [Theory]
    [MemberData(nameof(Problems))]
    public void Every_problem_has_plain_words(MailProblem problem)
    {
        Assert.EndsWith(".", MailProblemWords.Of(problem));
        Assert.EndsWith("(Code 550)", MailProblemWords.Of(problem, 550));
    }

    public static TheoryData<MailProblem> Problems() => [.. Enum.GetValues<MailProblem>()];

    [Fact]
    public void What_holds_a_password_or_a_message_never_prints_it()
    {
        Assert.Equal(nameof(SaveMailboxCommand), Save().ToString());
        Assert.Equal(nameof(MailServer), new MailServer("h", 465, null, null, "u", "secret").ToString());
        Assert.Equal(nameof(SendEmailCommand), new SendEmailCommand(Guid.NewGuid(), null, null, "a", "b", "c").ToString());
    }

    private static SaveMailboxCommand Save() => new("Me", "me@x.example", "me@x.example", "secret", "mail.x.example", 465, "mail.x.example", 993, true, 20);

    private static Mailbox Box(string fromName = "Me", string address = "me@x.example", string username = "me")
    {
        var box = Mailbox.Create(Guid.NewGuid(), Guid.NewGuid());
        box.Update(fromName, address, username, "mail.x.example", 465, null, null, true, 20);
        return box;
    }

    private static SentEmail Email(string toName = "Odette", string toAddress = "a@x.example", string subject = "Hello") => SentEmail.Create(
        Box(), Guid.NewGuid(), EmailKind.Message, toName, toAddress, subject, "Hi", null, Guid.NewGuid(), null, new DateOnly(2026, 7, 9), Now);

    private static DateTime Utc(string text) => DateTime.Parse(text, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
}

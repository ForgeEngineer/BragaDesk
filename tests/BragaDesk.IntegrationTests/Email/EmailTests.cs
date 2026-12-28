using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using BragaDesk.Application.Features.AccountSettings;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Features.Messages;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Crm;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MimeKit;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Email;

/// <summary>
/// Sending through a real SMTP server on this computer, encrypted and signed in: what arrives, what is refused, and that a
/// message is never sent twice and never lost.
/// </summary>
public sealed class EmailTests : IClassFixture<EmailTests.Setup>
{
    /// <summary>One API and one pair of mail servers for the class.</summary>
    public sealed class Setup : IDisposable
    {
        public Setup() => Factory = new BragaDeskApiFactory { Mail = Lab };

        public MailLab Lab { get; } = new();

        public BragaDeskApiFactory Factory { get; }

        public void Dispose()
        {
            Factory.Dispose();
            Lab.Dispose();
        }
    }

    private const string Address = "1 Main St\nMapleton, NC 28000";
    private readonly BragaDeskApiFactory _factory;
    private readonly MailLab _lab;

    public EmailTests(Setup setup)
    {
        (_factory, _lab) = (setup.Factory, setup.Lab);
        _lab.HasSentFolder = true;
        _factory.Clock.Reset();
    }

    // ---- What arrives ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_message_arrives_exactly_as_written_with_the_address_and_our_own_id()
    {
        var api = await ReadyAsync(fromName: "Sam Peña");
        var to = await PersonAsync(api, "Odette Núñez");
        var line = string.Join(' ', Enumerable.Repeat("a long line with ñ and “quotes”", 40));
        var body = $"Hi Odette,\n\n{line}\n\n.a line that starts with a dot\nFrom here on = 100% done\n\nSam";

        var sent = await SendAsync(api, to, subject: "Tu página web: ¿hablamos? — mañana", body: body);

        Assert.Equal((EmailStatus.Sent, null, null), (sent.Status, sent.Problem, sent.Notice));
        var (from, recipient, raw) = Assert.Single(_lab.To(to.Email!));
        Assert.Equal(("me@rivera.example", to.Email), (from, recipient));

        using var message = Parse(raw);
        Assert.Equal("Tu página web: ¿hablamos? — mañana", message.Subject);
        Assert.Equal(("Sam Peña", "me@rivera.example"), Only(message.From));
        Assert.Equal(("Odette Núñez", to.Email!), Only(message.To));
        Assert.Empty(message.Cc);
        Assert.Empty(message.Bcc);
        Assert.Empty(message.Attachments);
        var text = Assert.IsType<TextPart>(message.Body);
        Assert.Equal(("text/plain", "utf-8"), (text.ContentType.MimeType, text.ContentType.Charset));
        Assert.Equal($"{body}\n\n{Address}\n\nNot interested? Reply \"no thanks\" and I won't write again.", text.Text.ReplaceLineEndings("\n").TrimEnd('\n'));

        var id = await _factory.QueryDbAsync(db => db.SentEmails.IgnoreQueryFilters().Where(e => e.Id == sent.Id).Select(e => e.MessageId).SingleAsync());
        Assert.Equal($"{sent.Id:N}@rivera.example", id);
        Assert.Equal(id, message.MessageId);

        // On the wire: only plain characters, no line over the limit, and no header that tells more than it has to.
        Assert.All(raw, c => Assert.InRange(c, '\0', '\x7e'));
        Assert.All(raw.Split("\r\n"), l => Assert.InRange(l.Length, 0, 998));
        string[] headers = ["Content-Transfer-Encoding", "Content-Type", "Date", "From", "MIME-Version", "Message-Id", "Subject", "To"];
        Assert.Equal(headers, message.Headers.Concat(text.Headers).Select(h => h.Field).Order(StringComparer.Ordinal).Distinct());
    }

    [Fact]
    public async Task Sending_logs_the_activity_the_reminder_and_a_copy_and_the_text_can_be_read_again()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);

        var sent = await SendAsync(api, to, subject: "Your website");

        var activity = Assert.Single(await ActivitiesAsync(api, to));
        Assert.Equal(
            (ActivityType.Email, ActivityDirection.Outbound, "Sent an email: Your website", (Guid?)sent.Id, to.CompanyId),
            (activity.Type, activity.Direction, activity.Summary, activity.EmailId, activity.CompanyId));
        var task = Assert.Single((await api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?personId={to.Id}")).Items);
        Assert.Equal(($"Follow up with {to.Name}", (DateOnly?)Today().AddDays(7)), (task.Title, task.DueOn));

        var text = await api.GetAsync<EmailTextDto>($"/api/v1/emails/{sent.Id}");
        Assert.Equal(("Your website", to.Email), (text.Subject, text.ToAddress));
        Assert.StartsWith("Hi there!\n\n1 Main St\n", text.Text);
        var timeline = await api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/companies/{to.CompanyId}/timeline");
        Assert.Equal(sent.Id, Assert.Single(timeline.Items).EmailId);

        using var copy = Parse(Assert.Single(_lab.Copies, c => c.Contains(to.Email!)));
        Assert.Equal($"{sent.Id:N}@rivera.example", copy.MessageId);
    }

    [Fact]
    public async Task Without_the_reminder_there_is_no_task_and_with_a_date_it_is_on_that_day()
    {
        var api = await ReadyAsync();
        var (one, two) = (await PersonAsync(api), await PersonAsync(api));

        await SendAsync(api, one, extra: new { followUp = false });
        await SendAsync(api, two, extra: new { followUpOn = "2031-05-06" });

        Assert.Empty((await api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?personId={one.Id}")).Items);
        Assert.Equal(new DateOnly(2031, 5, 6), Assert.Single((await api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?personId={two.Id}")).Items).DueOn);
    }

    [Fact]
    public async Task The_footer_is_always_there_until_they_reply_and_then_it_is_a_choice()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        Assert.True((await ContextAsync(api, to)).FooterRequired);
        await SendAsync(api, to, extra: new { includeFooter = false });
        await api.LogAsync(ActivityType.Email, ActivityDirection.Inbound, "Yes, tell me more", to.CompanyId, to.Id);
        Assert.False((await ContextAsync(api, to)).FooterRequired);

        await SendAsync(api, to, extra: new { includeFooter = false, evenIfRecent = true });
        await SendAsync(api, to, extra: new { includeFooter = true, evenIfRecent = true });

        Assert.Equal([true, false, true], _lab.To(to.Email!).Select(m => Parse(m.Raw).TextBody!.Contains("Mapleton, NC")));
    }

    [Fact]
    public async Task A_copy_that_cannot_be_saved_is_only_a_notice_and_it_can_be_turned_off()
    {
        var api = await ReadyAsync();
        var (one, two) = (await PersonAsync(api), await PersonAsync(api));
        _lab.HasSentFolder = false;

        var sent = await SendAsync(api, one);
        Assert.Equal(EmailStatus.Sent, sent.Status);
        Assert.Contains("Sent folder", sent.Notice);

        await api.SendOkAsync<MailboxDto>(HttpMethod.Put, "/api/v1/mailbox", Mailbox(password: null, saveCopy: false));
        _lab.HasSentFolder = true;
        Assert.Null((await SendAsync(api, two)).Notice);
        Assert.DoesNotContain(_lab.Copies, c => c.Contains(two.Email!));
    }

    // ---- What goes wrong ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("refused", "recipient", 550)]
    [InlineData("spam", "refused the message", 554)]
    [InlineData("later", "few minutes", 450)]
    public async Task Refused_by_the_server_is_failed_with_a_reason_and_can_be_tried_again(string behaviour, string words, int code)
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api, address: $"{behaviour}-{Guid.NewGuid():N}@x.example");

        var failed = await SendAsync(api, to);

        Assert.Equal(EmailStatus.Failed, failed.Status);
        Assert.Contains(words, failed.Problem);
        Assert.Contains($"{code}", failed.Problem);
        Assert.Empty(await ActivitiesAsync(api, to));
        Assert.Equal(0, (await api.GetAsync<MailboxDto>("/api/v1/mailbox")).SentToday); // nothing went out, so it doesn't count

        // Corrected, with a new key: not "you emailed them today", because nothing was sent.
        var good = $"good-{Guid.NewGuid():N}@x.example";
        await api.SendOkAsync<PersonDto>(HttpMethod.Put, $"/api/v1/people/{to.Id}", new { name = to.Name, email = good, source = 7 });
        Assert.Equal(EmailStatus.Sent, (await SendAsync(api, to with { Email = good })).Status);
    }

    [Fact]
    public async Task A_wrong_password_is_failed_and_says_so()
    {
        var api = await ReadyAsync(password: "not the password");

        var failed = await SendAsync(api, await PersonAsync(api));

        Assert.Equal(EmailStatus.Failed, failed.Status);
        Assert.Contains("username or password", failed.Problem);
        var check = await api.SendOkAsync<MailboxCheckDto>(HttpMethod.Post, "/api/v1/mailbox/test");
        Assert.Equal((false, false, null), (check.Sending.Works, check.Incoming.Works, check.SentFolder.Works));
    }

    [Fact]
    public async Task Dropped_before_the_text_was_handed_over_is_failed()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api, address: $"drop-before-{Guid.NewGuid():N}@x.example");

        var failed = await SendAsync(api, to);

        Assert.Equal(EmailStatus.Failed, failed.Status);
        Assert.Contains("not sent", failed.Problem);
        Assert.Empty(_lab.To(to.Email!));
    }

    [Fact]
    public async Task Dropped_after_the_text_was_handed_over_is_unknown_and_never_sent_again_by_itself()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api, address: $"drop-after-{Guid.NewGuid():N}@x.example");
        var key = Guid.NewGuid();

        var unknown = await SendAsync(api, to, key);
        Assert.Equal(EmailStatus.Unknown, unknown.Status);
        Assert.Equal(EmailStatus.Unknown, (await SendAsync(api, to, key)).Status); // pressing again changes nothing
        await RecoverAsync();

        Assert.Single(_lab.To(to.Email!));
        Assert.Empty(await ActivitiesAsync(api, to));
        Assert.Equal(unknown.Id, Assert.Single(await api.GetAsync<List<EmailDto>>("/api/v1/emails/unknown")).Id);
        Assert.Equal(1, (await ComposeAsync(api, to)).SentToday); // it may have gone out, so it counts

        // "It was sent", pressed twice: recorded once.
        await Task.WhenAll(
            api.SendOkAsync<EmailDto>(HttpMethod.Post, $"/api/v1/emails/{unknown.Id}/was-sent"),
            api.SendOkAsync<EmailDto>(HttpMethod.Post, $"/api/v1/emails/{unknown.Id}/was-sent"));
        Assert.Equal(unknown.Id, Assert.Single(await ActivitiesAsync(api, to)).EmailId);
        Assert.Single((await api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?personId={to.Id}")).Items);
        Assert.Empty(await api.GetAsync<List<EmailDto>>("/api/v1/emails/unknown"));
        await ProblemAsync(await AgainAsync(api, unknown.Id), HttpStatusCode.Conflict, "email_not_unknown");
        Assert.Single(_lab.To(to.Email!));
    }

    [Fact]
    public async Task Send_again_sends_the_same_message_once_even_when_pressed_in_two_tabs()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api, address: $"drop-after-{Guid.NewGuid():N}@x.example");
        var unknown = await SendAsync(api, to, subject: "Only one more");

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => AgainAsync(api, unknown.Id)));

        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
        Assert.Equal(4, answers.Count(a => a.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(2, _lab.To(to.Email!).Count);
        Assert.All(_lab.To(to.Email!), m => Assert.Equal("Only one more", Parse(m.Raw).Subject));
        Assert.Equal(EmailStatus.Failed, await StatusAsync(unknown.Id)); // the first one is settled
    }

    // ---- Once, and never lost ----------------------------------------------------------------------------------------

    [Fact]
    public async Task Ten_simultaneous_sends_with_the_same_key_deliver_exactly_one()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        var key = Guid.NewGuid();

        var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => PostAsync(api, to, key)));

        Assert.Single(_lab.To(to.Email!));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        var ids = await Task.WhenAll(answers.Select(async a => (await a.Content.ReadFromJsonAsync<EmailDto>())!.Id));
        Assert.Single(ids.Distinct());
        Assert.Single(await ActivitiesAsync(api, to));
        Assert.Equal(EmailStatus.Sent, (await api.GetAsync<EmailDto>($"/api/v1/emails/by-key/{key}")).Status);
    }

    [Fact]
    public async Task A_used_key_with_another_text_sends_nothing_and_says_so()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        var key = Guid.NewGuid();
        await SendAsync(api, to, key);

        await ProblemAsync(await PostAsync(api, to, key, body: "Something else"), HttpStatusCode.Conflict, "email_key_used");

        Assert.Single(_lab.To(to.Email!));
    }

    [Fact]
    public async Task The_daily_limit_holds_with_simultaneous_sends_and_test_emails_count()
    {
        var api = await ReadyAsync(dailyLimit: 3);
        await api.SendOkAsync<EmailDto>(HttpMethod.Post, "/api/v1/mailbox/test-email", new { key = Guid.NewGuid() });
        var people = new List<PersonDto>();
        for (var i = 0; i < 6; i++)
        {
            people.Add(await PersonAsync(api));
        }

        var answers = await Task.WhenAll(people.Select(p => PostAsync(api, p, Guid.NewGuid())));

        Assert.Equal(2, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
        foreach (var refused in answers.Where(a => a.StatusCode != HttpStatusCode.OK))
        {
            await ProblemAsync(refused, HttpStatusCode.Conflict, "daily_email_limit");
        }

        Assert.Equal(2, people.Sum(p => _lab.To(p.Email!).Count));
        var compose = await ComposeAsync(api, people[0]);
        Assert.Equal((3, 3), (compose.SentToday, compose.DailyLimit));
        Assert.Contains("limit of 3", compose.Problem);
    }

    [Fact]
    public async Task The_limit_starts_again_at_the_accounts_own_midnight()
    {
        var api = await ReadyAsync(dailyLimit: 1);
        var (one, two) = (await PersonAsync(api), await PersonAsync(api));
        _factory.Clock.Set(new DateTime(2026, 7, 2, 3, 50, 0, DateTimeKind.Utc)); // 11:50 pm in New York
        await SendAsync(api, one);
        await ProblemAsync(await PostAsync(api, two, Guid.NewGuid()), HttpStatusCode.Conflict, "daily_email_limit");

        _factory.Clock.Set(new DateTime(2026, 7, 2, 4, 1, 0, DateTimeKind.Utc)); // 12:01 am

        Assert.Equal(EmailStatus.Sent, (await SendAsync(api, two)).Status);
    }

    [Fact]
    public async Task When_recording_fails_after_the_email_went_out_the_next_start_records_it_and_does_not_send_again()
    {
        var breaker = new Breaker();
        using var broken = _factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.ConfigureDbContext<Infrastructure.Persistence.AppDbContext>(o => o.AddInterceptors(breaker))));
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        var client = broken.CreateClient(new() { HandleCookies = false });
        client.DefaultRequestHeaders.Authorization = api.Http.DefaultRequestHeaders.Authorization;
        var key = Guid.NewGuid();

        var answer = await client.PostAsJsonAsync("/api/v1/emails", Body(to, key));

        // The person is told the truth: it was sent.
        Assert.Equal(EmailStatus.Sent, (await answer.Content.ReadFromJsonAsync<EmailDto>())!.Status);
        Assert.True(breaker.Broke >= 1);
        Assert.Empty(await ActivitiesAsync(api, to));
        Assert.Empty((await api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?personId={to.Id}")).Items); // all or nothing
        Assert.Equal(EmailStatus.Sent, (await SendAsync(api, to, key)).Status);                              // the same key: still no second email

        // The app starts again, with its real background service.
        using var restarted = new BragaDeskApiFactory { Mail = _lab, RunsEmailRecovery = true };
        restarted.CreateBareClient();
        for (var i = 0; i < 100 && (await ActivitiesAsync(api, to)).Count == 0; i++)
        {
            await Task.Delay(100);
        }

        Assert.Single(await ActivitiesAsync(api, to));
        Assert.Single((await api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?personId={to.Id}")).Items);
        Assert.Single(_lab.To(to.Email!));
        await RecoverAsync();
        Assert.Single(await ActivitiesAsync(api, to)); // and only once
    }

    [Fact]
    public async Task An_email_the_app_stopped_in_the_middle_of_becomes_unknown_but_one_on_its_way_is_left_alone()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        var (old, fresh) = (await SeedSendingAsync(api, to), await SeedSendingAsync(api, to));
        await _factory.QueryDbAsync(db => db.SentEmails.IgnoreQueryFilters().Where(e => e.Id == old)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.CreatedUtc, DateTime.UtcNow.AddMinutes(-6))));

        await RecoverAsync();

        Assert.Equal((EmailStatus.Unknown, EmailStatus.Sending), (await StatusAsync(old), await StatusAsync(fresh)));
        Assert.Empty(_lab.To(to.Email!));
    }

    // ---- Checked again when sending ----------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Do_not_contact_set_after_the_window_was_opened_still_blocks(bool person)
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        Assert.Null((await ComposeAsync(api, to)).Problem);
        var url = person ? $"/api/v1/people/{to.Id}/do-not-contact" : $"/api/v1/companies/{to.CompanyId}/do-not-contact";
        (await api.SendAsync(HttpMethod.Put, url, new { doNotContact = true })).EnsureSuccessStatusCode();

        await ProblemAsync(await PostAsync(api, to, Guid.NewGuid()), HttpStatusCode.Conflict, "do_not_contact");

        Assert.Empty(_lab.To(to.Email!));
    }

    [Fact]
    public async Task An_address_that_opted_out_under_another_name_is_blocked_too()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        var other = await api.CreateCompanyAsync("Same address Inc", new { email = to.Email!.ToUpperInvariant() });
        (await api.SendAsync(HttpMethod.Put, $"/api/v1/companies/{other.Id}/do-not-contact", new { doNotContact = true })).EnsureSuccessStatusCode();

        await ProblemAsync(await PostAsync(api, to, Guid.NewGuid()), HttpStatusCode.Conflict, "do_not_contact");
    }

    [Fact]
    public async Task Another_accounts_contact_is_404_and_another_users_mailbox_does_not_exist_for_me()
    {
        var api = await ReadyAsync();
        var mine = await PersonAsync(api);
        var stranger = await ReadyAsync();
        await ProblemAsync(await PostAsync(stranger, mine, Guid.NewGuid()), HttpStatusCode.NotFound, "not_found");
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Http.GetAsync($"/api/v1/emails/compose?personId={mine.Id}")).StatusCode);

        // A colleague in the same account: no mailbox of their own, and no way to use or read mine.
        var colleague = await AddMemberAsync(api.AccountId);
        var theirs = await colleague.GetAsync<MailboxDto>("/api/v1/mailbox");
        Assert.Equal((MailboxState.NotConnected, null), (theirs.State, theirs.Settings));
        await ProblemAsync(await PostAsync(colleague, mine, Guid.NewGuid()), HttpStatusCode.Conflict, "mailbox_not_connected");
        await ProblemAsync(await colleague.SendAsync(HttpMethod.Post, "/api/v1/mailbox/test"), HttpStatusCode.Conflict, "mailbox_not_connected");
        (await colleague.SendAsync(HttpMethod.Delete, "/api/v1/mailbox")).EnsureSuccessStatusCode();
        Assert.Equal(MailboxState.Connected, (await api.GetAsync<MailboxDto>("/api/v1/mailbox")).State);

        // What is on the shared timeline can be read there; my test email and how my emails went can't.
        var key = Guid.NewGuid();
        var sent = await SendAsync(api, mine, key);
        var test = await api.SendOkAsync<EmailDto>(HttpMethod.Post, "/api/v1/mailbox/test-email", new { key = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.OK, (await colleague.Http.GetAsync($"/api/v1/emails/{sent.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await colleague.Http.GetAsync($"/api/v1/emails/{test.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await colleague.Http.GetAsync($"/api/v1/emails/by-key/{key}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await colleague.SendAsync(HttpMethod.Post, $"/api/v1/emails/{sent.Id}/was-sent")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AgainAsync(colleague, sent.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Http.GetAsync($"/api/v1/emails/{sent.Id}")).StatusCode);

        // My encrypted password, copied into their row, can't be read there.
        var secret = await _factory.QueryDbAsync(db => db.Mailboxes.IgnoreQueryFilters().Where(m => m.AccountId == api.AccountId).Select(m => m.ProtectedPassword).SingleAsync());
        await colleague.SendOkAsync<MailboxDto>(HttpMethod.Put, "/api/v1/mailbox", Mailbox());
        await _factory.QueryDbAsync(db => db.Mailboxes.IgnoreQueryFilters().Where(m => m.AccountId == api.AccountId && m.ProtectedPassword != secret)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ProtectedPassword, secret)));
        Assert.Equal(MailboxState.PasswordNeeded, (await colleague.GetAsync<MailboxDto>("/api/v1/mailbox")).State);
        await ProblemAsync(await PostAsync(colleague, mine, Guid.NewGuid()), HttpStatusCode.Conflict, "mailbox_password_needed");
    }

    [Theory]
    [InlineData("subject", "Hello\r\nBcc: everyone@x.example")]
    [InlineData("subject", "Hello\nX: y")]
    [InlineData("subject", "Hello\u2028there")]
    [InlineData("subject", "About {Company}")]
    [InlineData("subject", " ")]
    [InlineData("body", "Hi {FirstName}")]
    [InlineData("body", "")]
    [InlineData("to", "a@x.example\r\nBcc: b@x.example")]
    [InlineData("to", "a@x.example, b@x.example")]
    public async Task What_must_not_go_out_is_422_on_its_field(string field, string value)
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        var body = Body(to, Guid.NewGuid());
        body[field] = value;

        var problem = await ProblemAsync(await api.Http.PostAsJsonAsync("/api/v1/emails", body), HttpStatusCode.UnprocessableEntity, "validation_failed");

        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), problem.ToString());
        Assert.Empty(_lab.To(to.Email!));
    }

    [Fact]
    public async Task A_name_with_a_hidden_line_break_or_a_bad_address_in_the_database_stops_the_email()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        await _factory.QueryDbAsync(db => db.People.IgnoreQueryFilters().Where(p => p.Id == to.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Name, "Eve\r\nBcc: everyone@x.example")));
        await ProblemAsync(await PostAsync(api, to, Guid.NewGuid()), HttpStatusCode.UnprocessableEntity, "unsafe_address");

        var mine = await ProblemAsync(
            await api.SendAsync(HttpMethod.Put, "/api/v1/mailbox", Mailbox(fromName: "Me\r\nBcc: x@x.example")), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(mine.GetProperty("errors").TryGetProperty("fromName", out _));
        Assert.Empty(_lab.To(to.Email!));
    }

    [Fact]
    public async Task No_postal_address_no_address_of_theirs_or_a_changed_one_sends_nothing()
    {
        var api = await ReadyAsync(postalAddress: "");
        var to = await PersonAsync(api);
        var context = await ContextAsync(api, to);
        Assert.Null(context.Footer);
        Assert.Equal([MessagePiece.PostalAddress], context.Empty.Except([MessagePiece.WhatWeDo]));
        var missing = await ProblemAsync(await PostAsync(api, to, Guid.NewGuid()), HttpStatusCode.Conflict, "message_incomplete");
        Assert.Equal([(int)MessagePiece.PostalAddress], missing.GetProperty("missing").EnumerateArray().Select(m => m.GetInt32()));

        var changed = await ProblemAsync(await PostAsync(api, to with { Email = "old@x.example" }, Guid.NewGuid()), HttpStatusCode.Conflict, "recipient_changed");
        Assert.Contains(to.Email!, changed.GetProperty("detail").GetString());

        var silent = await api.CreatePersonAsync("No Address", (await api.CreateCompanyAsync("No address Inc")).Id);
        var compose = await ComposeAsync(api, silent);
        Assert.Null(compose.To);
        Assert.Contains("no email address", compose.Problem);
        await ProblemAsync(await PostAsync(api, silent with { Email = "x@x.example" }, Guid.NewGuid()), HttpStatusCode.UnprocessableEntity, "no_email_address");
    }

    [Fact]
    public async Task Emailed_in_the_last_days_asks_first()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api, "Odette Smith");
        await api.LogAsync(ActivityType.Email, ActivityDirection.Outbound, "From my phone", to.CompanyId, to.Id, occurredUtc: DateTime.UtcNow.AddDays(-1));
        Assert.Equal("yesterday", (await ComposeAsync(api, to)).RecentlyEmailed);

        var asked = await ProblemAsync(await PostAsync(api, to, Guid.NewGuid()), HttpStatusCode.Conflict, "emailed_recently");
        Assert.Equal(("You emailed Odette yesterday.", "yesterday"), (asked.GetProperty("detail").GetString(), asked.GetProperty("when").GetString()));
        Assert.Empty(_lab.To(to.Email!));

        await SendAsync(api, to, extra: new { evenIfRecent = true });
        Assert.Single(_lab.To(to.Email!));
        Assert.Equal("today", (await ComposeAsync(api, to)).RecentlyEmailed);
    }

    // ---- The mailbox -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Test_connection_says_each_part_and_the_test_email_goes_to_me()
    {
        var api = await ReadyAsync();
        var me = $"me-{Guid.NewGuid():N}@rivera.example";
        await api.SendOkAsync<MailboxDto>(HttpMethod.Put, "/api/v1/mailbox", Mailbox(address: me));

        var check = await api.SendOkAsync<MailboxCheckDto>(HttpMethod.Post, "/api/v1/mailbox/test");
        Assert.Equal((true, true, true), (check.Sending.Works, check.Incoming.Works, check.SentFolder.Works));
        _lab.HasSentFolder = false;
        Assert.False((await api.SendOkAsync<MailboxCheckDto>(HttpMethod.Post, "/api/v1/mailbox/test")).SentFolder.Works);

        var key = Guid.NewGuid();
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => api.SendOkAsync<EmailDto>(HttpMethod.Post, "/api/v1/mailbox/test-email", new { key })));
        Assert.Equal((me, me), (Assert.Single(_lab.To(me)).From, me));
        Assert.Equal(1, (await api.GetAsync<MailboxDto>("/api/v1/mailbox")).SentToday);

        // Sending works without incoming mail.
        await api.SendOkAsync<MailboxDto>(HttpMethod.Put, "/api/v1/mailbox", Mailbox(password: null, imap: false));
        check = await api.SendOkAsync<MailboxCheckDto>(HttpMethod.Post, "/api/v1/mailbox/test");
        Assert.Equal((true, null, null), (check.Sending.Works, check.Incoming.Works, check.SentFolder.Works));
    }

    [Fact]
    public async Task The_password_is_kept_only_for_the_same_servers_and_disconnect_deletes_it()
    {
        var api = await ReadyAsync();
        await api.SendOkAsync<MailboxDto>(HttpMethod.Put, "/api/v1/mailbox", Mailbox(password: null, fromName: "New name"));

        var moved = Mailbox(password: null);
        moved["smtpHost"] = "evil.example";
        var problem = await ProblemAsync(await api.SendAsync(HttpMethod.Put, "/api/v1/mailbox", moved), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("password", out _));

        var left = await api.SendOkAsync<MailboxDto>(HttpMethod.Delete, "/api/v1/mailbox");
        Assert.Equal((MailboxState.NotConnected, "New name"), (left.State, left.Settings!.FromName));
        Assert.Null(await _factory.QueryDbAsync(db => db.Mailboxes.IgnoreQueryFilters().Where(m => m.AccountId == api.AccountId).Select(m => m.ProtectedPassword).SingleAsync()));
        await ProblemAsync(await PostAsync(api, await PersonAsync(api), Guid.NewGuid()), HttpStatusCode.Conflict, "mailbox_not_connected");
    }

    [Fact]
    public async Task The_password_and_the_message_never_reach_a_response_the_log_or_the_database_in_plain_text()
    {
        var log = new ConcurrentQueue<string>();
        using var app = _factory.WithWebHostBuilder(b => b.ConfigureLogging(l => l.AddProvider(new Capture(log)).SetMinimumLevel(LogLevel.Trace)));
        var api = await ReadyAsync();
        var client = app.CreateClient(new() { HandleCookies = false });
        client.DefaultRequestHeaders.Authorization = api.Http.DefaultRequestHeaders.Authorization;
        const string wrong = "Wr0ng-Secret-Pass";
        var people = new[] { await PersonAsync(api), await PersonAsync(api, address: $"spam-{Guid.NewGuid():N}@x.example"), await PersonAsync(api, address: $"drop-after-{Guid.NewGuid():N}@x.example") };

        var said = new StringBuilder();
        async Task DoAsync(HttpMethod method, string url, object? body = null)
        {
            var response = await client.SendAsync(new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) });
            said.AppendLine(await response.Content.ReadAsStringAsync());
        }

        foreach (var password in new[] { MailLab.Password, wrong })
        {
            await DoAsync(HttpMethod.Put, "/api/v1/mailbox", Mailbox(password: password));
            await DoAsync(HttpMethod.Get, "/api/v1/mailbox");
            await DoAsync(HttpMethod.Post, "/api/v1/mailbox/test");
            await DoAsync(HttpMethod.Post, "/api/v1/mailbox/test-email", new { key = Guid.NewGuid() });
            foreach (var to in people)
            {
                await DoAsync(HttpMethod.Post, "/api/v1/emails", Body(to, Guid.NewGuid(), "SecretSubject", "SecretBody", new { evenIfRecent = true }));
            }
        }

        var invalid = Mailbox(password: wrong);
        invalid["smtpPort"] = 0;
        await DoAsync(HttpMethod.Put, "/api/v1/mailbox", invalid);

        var written = string.Join('\n', log);
        Assert.Contains("NotSent", written); // the capture works, and says what happened
        Assert.Contains("554", written);
        foreach (var secret in new[] { MailLab.Password, wrong })
        {
            Assert.DoesNotContain(secret, said.ToString());
            Assert.DoesNotContain(secret, written);
            Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)), written);
        }

        // PostgreSQL's parameters are never logged, so not even a trace level shows these.
        string[] texts = ["SecretSubject", "SecretBody", "me@rivera.example", .. people.Select(p => p.Email!)];
        Assert.All(texts, t => Assert.DoesNotContain(t, written));

        var row = await _factory.QueryDbAsync(db => db.Database.SqlQuery<string>($"""SELECT m::text AS "Value" FROM "Mailboxes" m WHERE "AccountId" = {api.AccountId}""").SingleAsync());
        Assert.Contains("me@rivera.example", row);
        Assert.DoesNotContain(wrong, row);
        Assert.DoesNotContain(MailLab.Password, row);
    }

    [Fact]
    public async Task What_the_AI_gets_from_a_sent_email_is_its_date_and_subject_only()
    {
        var api = await ReadyAsync();
        await api.SendOkAsync<AccountSettingsDto>(HttpMethod.Put, "/api/v1/account/settings", Settings(Address, aiEnabled: true));
        var to = await PersonAsync(api);
        await SendAsync(api, to, subject: "Your website", body: "TextOnlyForThem");
        var template = await api.PostAsync<JsonElement>("/api/v1/templates", new { name = "Again", channel = 1, subject = "Hello", body = "Hi {FirstName}" });
        _factory.Ai.Script("nonsense", "nonsense");

        await api.SendAsync(HttpMethod.Post, $"/api/v1/templates/{template.GetProperty("id").GetGuid()}/draft", new { personId = to.Id });

        var asked = _factory.Ai.Calls.Last().Request.Input;
        Assert.Contains("Sent an email: Your website", asked);
        Assert.DoesNotContain("TextOnlyForThem", asked);
        Assert.DoesNotContain(to.Email!, asked);
        Assert.DoesNotContain("me@rivera.example", asked);
        Assert.DoesNotContain("Main St", asked);
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------------

    private static DateOnly Today() => AccountCalendar.Today(DateTime.UtcNow, "America/New_York");

    private static object Settings(string postalAddress, bool aiEnabled = false) =>
        new { timeZoneId = "America/New_York", followUpCadenceDays = 7, followUpMaxAttempts = 3, staleDealDays = 14, postalAddress, aiEnabled };

    private Dictionary<string, object?> Mailbox(
        string? password = MailLab.Password, string fromName = "Sam", string address = "me@rivera.example", bool saveCopy = true, int dailyLimit = 20, bool imap = true) => new()
        {
            ["fromName"] = fromName, ["emailAddress"] = address, ["username"] = "me@rivera.example", ["password"] = password,
            ["smtpHost"] = "localhost", ["smtpPort"] = _lab.SmtpPort, ["imapHost"] = imap ? "localhost" : null, ["imapPort"] = imap ? _lab.ImapPort : null,
            ["saveCopy"] = saveCopy, ["dailyLimit"] = dailyLimit,
        };

    /// <summary>A new account whose owner's mailbox is connected.</summary>
    [Fact]
    public async Task While_the_message_is_still_being_checked_nobody_is_told_that_it_was_not_sent()
    {
        var saving = new HoldsTheEmail();
        using var app = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(saving))));
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        using var page = app.CreateClient(new() { HandleCookies = false });
        page.DefaultRequestHeaders.Authorization = api.Http.DefaultRequestHeaders.Authorization;
        var key = Guid.NewGuid();

        var pressed = page.PostAsJsonAsync("/api/v1/emails", Body(to, key));
        await saving.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var asked = page.GetAsync($"/api/v1/emails/by-key/{key}"); // the page was loaded again
        await Task.WhenAny(asked, Task.Delay(700));
        saving.GoOn.SetResult();

        await api.Http.ExpectAsync(await asked.WaitAsync(TimeSpan.FromSeconds(20)), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, (await pressed).StatusCode);
        Assert.Single(_lab.To(to.Email!));
        // What never arrived is still answered at once.
        Assert.Equal(HttpStatusCode.NotFound, (await page.GetAsync($"/api/v1/emails/by-key/{Guid.NewGuid()}").WaitAsync(TimeSpan.FromSeconds(20))).StatusCode);
    }

    /// <summary>A message arrived and is not saved yet.</summary>
    private sealed class HoldsTheEmail : SaveChangesInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource GoOn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<SentEmail>().Any(e => e.State == EntityState.Added))
            {
                Reached.TrySetResult();
                await GoOn.Task;
            }

            return result;
        }
    }

    private async Task<CrmApi> ReadyAsync(string password = MailLab.Password, string fromName = "Sam", int dailyLimit = 20, string postalAddress = Address)
    {
        var api = await CrmApi.SignUpAsync(_factory, "Rivera Co");
        await api.SendOkAsync<AccountSettingsDto>(HttpMethod.Put, "/api/v1/account/settings", Settings(postalAddress));
        var mailbox = await api.SendOkAsync<MailboxDto>(HttpMethod.Put, "/api/v1/mailbox", Mailbox(password, fromName, dailyLimit: dailyLimit));
        Assert.Equal(MailboxState.Connected, mailbox.State);
        return api;
    }

    private static async Task<PersonDto> PersonAsync(CrmApi api, string name = "Pat Lee", string? address = null)
    {
        var company = await api.CreateCompanyAsync($"Co {Guid.NewGuid():N}");
        return await api.CreatePersonAsync(name, company.Id, new { email = address ?? $"to-{Guid.NewGuid():N}@x.example" });
    }

    private static Dictionary<string, object?> Body(PersonDto to, Guid key, string subject = "Hello", string body = "Hi there!", object? extra = null)
    {
        var all = new Dictionary<string, object?> { ["key"] = key, ["companyId"] = to.CompanyId, ["personId"] = to.Id, ["to"] = to.Email, ["subject"] = subject, ["body"] = body };
        foreach (var property in extra?.GetType().GetProperties() ?? [])
        {
            all[property.Name] = property.GetValue(extra);
        }

        return all;
    }

    private static Task<HttpResponseMessage> PostAsync(CrmApi api, PersonDto to, Guid key, string subject = "Hello", string body = "Hi there!", object? extra = null) =>
        api.Http.PostAsJsonAsync("/api/v1/emails", Body(to, key, subject, body, extra));

    private static async Task<EmailDto> SendAsync(CrmApi api, PersonDto to, Guid? key = null, string subject = "Hello", string body = "Hi there!", object? extra = null)
    {
        var response = await PostAsync(api, to, key ?? Guid.NewGuid(), subject, body, extra);
        await api.Http.ExpectAsync(response, HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<EmailDto>())!;
    }

    private static Task<HttpResponseMessage> AgainAsync(CrmApi api, Guid id) =>
        api.SendAsync(HttpMethod.Post, $"/api/v1/emails/{id}/send-again", new { key = Guid.NewGuid() });

    private static Task<ComposeEmailDto> ComposeAsync(CrmApi api, PersonDto to) => api.GetAsync<ComposeEmailDto>($"/api/v1/emails/compose?personId={to.Id}");

    private static Task<MessageContextDto> ContextAsync(CrmApi api, PersonDto to) => api.GetAsync<MessageContextDto>($"/api/v1/messages/context?personId={to.Id}");

    private static async Task<IReadOnlyList<ActivityDto>> ActivitiesAsync(CrmApi api, PersonDto to) =>
        (await api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/activities?personId={to.Id}")).Items;

    private Task<EmailStatus> StatusAsync(Guid id) =>
        _factory.QueryDbAsync(db => db.SentEmails.IgnoreQueryFilters().Where(e => e.Id == id).Select(e => e.Status).SingleAsync());

    private async Task RecoverAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<EmailRecovery>().RunAsync(CancellationToken.None);
    }

    private async Task<Guid> SeedSendingAsync(CrmApi api, PersonDto to)
    {
        var mailbox = await _factory.QueryDbAsync(db => db.Mailboxes.IgnoreQueryFilters().AsNoTracking().SingleAsync(m => m.AccountId == api.AccountId));
        var email = SentEmail.Create(mailbox, Guid.NewGuid(), EmailKind.Message, to.Name, to.Email!, "Hello", "Hi", null, to.CompanyId, to.Id, null, DateTime.UtcNow);
        await _factory.SeedAsync(email);
        return email.Id;
    }

    private async Task<CrmApi> AddMemberAsync(Guid accountId)
    {
        var email = AuthHttp.NewEmail();
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = AppUser.Create(accountId, email, "Member", DateTime.UtcNow);
            Assert.True((await users.CreateAsync(user, AuthHttp.StrongPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, UserRoles.Member)).Succeeded);
        }

        var login = await AuthHttp.LoginAsync(_factory.CreateBareClient(), email);
        return CrmApi.ForToken(_factory, await AuthHttp.AccessTokenAsync(login), accountId);
    }

    private static MimeMessage Parse(string raw) => MimeMessage.Load(new MemoryStream(Encoding.Latin1.GetBytes(raw)));

    private static (string? Name, string Address) Only(InternetAddressList list)
    {
        var one = Assert.IsType<MailboxAddress>(Assert.Single(list));
        return (one.Name, one.Address);
    }

    /// <summary>Fails every save that adds an activity: the email is out, and recording it does not work.</summary>
    private sealed class Breaker : SaveChangesInterceptor
    {
        public int Broke { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<Activity>().Any(e => e.State == EntityState.Added))
            {
                Broke++;
                throw new DbUpdateException("broken by the test");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class Capture(ConcurrentQueue<string> lines) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lines.Enqueue(formatter(state, exception));
            if (exception is not null)
            {
                lines.Enqueue(exception.ToString());
            }
        }

        public void Dispose()
        {
        }
    }
}

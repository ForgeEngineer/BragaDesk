using System.Net;
using System.Text.Json;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Replies;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Email;
using MimeKit;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;
using static BragaDesk.IntegrationTests.Team.TeamWorld;

namespace BragaDesk.IntegrationTests.Team;

/// <summary>"Ana called them yesterday. Contact them anyway?", in every way a message leaves.</summary>
public sealed class ContactQuestionEndpointTests(EmailTests.Setup setup) : IClassFixture<EmailTests.Setup>
{
    private readonly BragaDeskApiFactory _factory = setup.Factory;
    private readonly MailLab _lab = setup.Lab;

    private sealed record Check(string? Text, string? Seen);

    private static Task<Check> CheckAsync(CrmApi api, PersonDto to) => api.GetAsync<Check>($"/api/v1/messages/contact-check?personId={to.Id}");

    private static Task<HttpResponseMessage> CopyAsync(CrmApi api, PersonDto to, string? seenContact = null) =>
        api.Http.PostAsJsonAsync("/api/v1/messages/check", new { channel = 2, companyId = to.CompanyId, personId = to.Id, body = "Hi there!", seenContact });

    [Fact]
    public async Task A_teammates_call_is_asked_about_once_on_every_way_out()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await WithMailboxesAsync(_lab, sam, ana);
        var to = await OdetteAsync(sam.Api);
        Assert.Null((await CheckAsync(sam.Api, to)).Text);

        await ana.Api.LogAsync(personId: to.Id, occurredUtc: DateTime.UtcNow.AddDays(-1));
        var asked = await CheckAsync(sam.Api, to);
        Assert.Equal($"Ana is in charge of {to.CompanyName}, and called Odette yesterday.", asked.Text);
        Assert.Null((await CheckAsync(ana.Api, to)).Text); // her own

        var problem = await ProblemAsync(await PostEmailAsync(sam.Api, to), HttpStatusCode.Conflict, "emailed_recently");
        Assert.Equal((asked.Text, asked.Seen, true), (problem.GetProperty("detail").GetString(), problem.GetProperty("seen").GetString(), problem.GetProperty("team").GetBoolean()));
        await ProblemAsync(await CopyAsync(sam.Api, to), HttpStatusCode.Conflict, "emailed_recently");
        // Answering the question about one's own email is no answer to this one.
        await ProblemAsync(await PostEmailAsync(sam.Api, to, extra: new { evenIfRecent = true }), HttpStatusCode.Conflict, "emailed_recently");
        Assert.Empty(_lab.To(to.Email!));

        await sam.Api.Http.ExpectAsync(await CopyAsync(sam.Api, to, asked.Seen), HttpStatusCode.OK);
        await sam.Api.Http.ExpectAsync(await PostEmailAsync(sam.Api, to, asked.Seen), HttpStatusCode.OK);
        Assert.Single(_lab.To(to.Email!));
    }

    [Fact]
    public async Task Anyone_at_the_company_counts_and_so_does_whoever_is_in_charge()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var to = await OdetteAsync(sam.Api);
        var colleague = await sam.Api.CreatePersonAsync("Milo Tarn", to.CompanyId);
        await sam.Api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{to.CompanyId}/in-charge", new { userId = sam.Id });
        await ana.Api.LogAsync(ActivityType.LinkedInMessage, personId: colleague.Id);
        Assert.Equal("Ana wrote to Milo on LinkedIn today.", (await CheckAsync(sam.Api, to)).Text);

        var quiet = await OdetteAsync(sam.Api);
        await sam.Api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{quiet.CompanyId}/in-charge", new { userId = ana.Id });
        Assert.Equal($"Ana is in charge of {quiet.CompanyName}.", (await CheckAsync(sam.Api, quiet)).Text);
    }

    [Fact]
    public async Task Fifteen_days_ago_a_note_a_call_from_them_and_an_import_are_nothing_to_ask_about()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var to = await OdetteAsync(sam.Api);
        await ana.Api.LogAsync(personId: to.Id, occurredUtc: DateTime.UtcNow.AddDays(-15.5));
        await ana.Api.LogAsync(ActivityType.Note, ActivityDirection.Internal, personId: to.Id);
        await ana.Api.LogAsync(ActivityType.Call, ActivityDirection.Inbound, personId: to.Id);
        await sam.Api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{to.CompanyId}/in-charge", new { userId = (Guid?)null });
        Assert.Null((await CheckAsync(sam.Api, to)).Text);
    }

    [Fact]
    public async Task Something_new_after_the_answer_asks_again()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await WithMailboxesAsync(_lab, sam);
        var to = await OdetteAsync(sam.Api);
        await ana.Api.LogAsync(personId: to.Id, occurredUtc: DateTime.UtcNow.AddDays(-2));
        var asked = await CheckAsync(sam.Api, to);

        await ana.Api.LogAsync(ActivityType.LinkedInMessage, personId: to.Id);
        var again = await ProblemAsync(await PostEmailAsync(sam.Api, to, asked.Seen), HttpStatusCode.Conflict, "emailed_recently");
        Assert.Contains("wrote to Odette on LinkedIn today", again.GetProperty("detail").GetString());
        Assert.Empty(_lab.To(to.Email!));
    }

    [Fact]
    public async Task One_question_for_my_own_email_and_the_teammates_call()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await WithMailboxesAsync(_lab, sam);
        var to = await OdetteAsync(sam.Api);
        await sam.Api.LogAsync(ActivityType.Email, personId: to.Id, occurredUtc: DateTime.UtcNow.AddDays(-2));
        await ana.Api.LogAsync(personId: to.Id, occurredUtc: DateTime.UtcNow.AddDays(-1));

        var asked = await ProblemAsync(await PostEmailAsync(sam.Api, to), HttpStatusCode.Conflict, "emailed_recently");
        Assert.Equal("You emailed Odette 2 days ago. Ana called Odette yesterday.", asked.GetProperty("detail").GetString());
        await sam.Api.Http.ExpectAsync(await PostEmailAsync(sam.Api, to, asked.GetProperty("seen").GetString()), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Do_not_contact_is_stronger_than_the_question_and_than_its_answer()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await WithMailboxesAsync(_lab, sam);
        var to = await OdetteAsync(sam.Api);
        await ana.Api.LogAsync(personId: to.Id);
        var seen = (await CheckAsync(sam.Api, to)).Seen;
        await ana.Api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{to.CompanyId}/do-not-contact", new { doNotContact = true });

        await ProblemAsync(await sam.Api.Http.GetAsync($"/api/v1/messages/contact-check?personId={to.Id}"), HttpStatusCode.Conflict, "do_not_contact");
        await ProblemAsync(await CopyAsync(sam.Api, to, seen), HttpStatusCode.Conflict, "do_not_contact");
        await ProblemAsync(await PostEmailAsync(sam.Api, to, seen), HttpStatusCode.Conflict, "do_not_contact");
    }

    /// <summary>The one that must never fail: whoever is second gets the question, however close they are.</summary>
    [Fact]
    public async Task Two_people_pressing_Send_at_the_same_time_never_both_get_through()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await WithMailboxesAsync(_lab, sam, ana);
        for (var round = 0; round < 8; round++)
        {
            var to = await OdetteAsync(sam.Api);
            var answers = await Task.WhenAll(PostEmailAsync(sam.Api, to), PostEmailAsync(ana.Api, to));

            Assert.Single(_lab.To(to.Email!));
            Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
            var asked = await ProblemAsync(Assert.Single(answers, a => a.StatusCode != HttpStatusCode.OK), HttpStatusCode.Conflict, "emailed_recently");
            Assert.True(asked.GetProperty("team").GetBoolean());
            Assert.Contains("emailed Odette today", asked.GetProperty("detail").GetString());
        }
    }

    [Fact]
    public async Task An_email_of_unknown_outcome_counts_for_the_others_and_send_again_asks_only_about_what_is_new()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await WithMailboxesAsync(_lab, sam, ana);
        var company = await sam.Api.CreateCompanyAsync($"Co {Guid.NewGuid():N}");
        var to = await sam.Api.CreatePersonAsync("Odette Fenwick", company.Id, new { email = $"drop-after-{Guid.NewGuid():N}@x.example" });
        var sent = await PostEmailAsync(sam.Api, to);
        var unknown = (await sent.Content.ReadFromJsonAsync<EmailDto>())!;
        Assert.Equal(EmailStatus.Unknown, unknown.Status);

        Assert.Equal("Sam emailed Odette today.", (await CheckAsync(ana.Api, to)).Text);
        await ana.Api.LogAsync(personId: to.Id);
        var asked = await ProblemAsync(
            await sam.Api.Http.PostAsJsonAsync($"/api/v1/emails/{unknown.Id}/send-again", new { key = Guid.NewGuid() }), HttpStatusCode.Conflict, "emailed_recently");
        Assert.Contains("Ana called Odette today", asked.GetProperty("detail").GetString());
        Assert.Single(_lab.To(to.Email!));

        await sam.Api.Http.ExpectAsync(
            await sam.Api.Http.PostAsJsonAsync(
                $"/api/v1/emails/{unknown.Id}/send-again", new { key = Guid.NewGuid(), seenContact = asked.GetProperty("seen").GetString() }),
            HttpStatusCode.OK);
        Assert.Equal(2, _lab.To(to.Email!).Count);
    }

    // ---- Email and replies ----

    [Fact]
    public async Task A_reply_belongs_to_the_mailbox_teammates_see_that_it_came_but_never_its_text()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await WithMailboxesAsync(_lab, sam, ana);
        var to = await OdetteAsync(sam.Api);
        var sent = (await (await PostEmailAsync(ana.Api, to)).Content.ReadFromJsonAsync<EmailDto>())!;
        Assert.Equal(ana.Id, (await sam.Api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{to.CompanyId}")).Company.InChargeUserId);

        var reply = new MimeMessage { Subject = "Re: PrivateSubject", MessageId = $"{Guid.NewGuid():N}@x.example", InReplyTo = $"{sent.Id:N}@rivera.example", Body = new TextPart("plain") { Text = "PrivateWords" } };
        reply.From.Add(new MailboxAddress("Odette Fenwick", to.Email));
        reply.To.Add(new MailboxAddress("Ana", "ana@rivera.example"));
        _lab.Mailbox(MailUser(ana)).Put(reply);
        await ana.Api.SendOkAsync<MailboxDto>(HttpMethod.Post, "/api/v1/mailbox/check");

        var mine = await ana.Api.GetAsync<JsonElement>("/api/v1/today");
        Assert.Equal(1, mine.GetProperty("total").GetInt32());
        Assert.Equal("PrivateWords", mine.GetProperty("items")[0].GetProperty("reasons")[0].GetProperty("excerpt").GetString());
        Assert.Equal(0, (await sam.Api.GetAsync<JsonElement>("/api/v1/today")).GetProperty("total").GetInt32());

        await sam.Api.Http.ExpectAsync(await sam.Api.SendAsync(HttpMethod.Put, "/api/v1/today/view", new { everybody = true }), HttpStatusCode.NoContent);
        var everybody = await sam.Api.Http.GetStringAsync("/api/v1/today");
        Assert.Contains("Odette Fenwick replied to Ana today", everybody);
        foreach (var url in new[] { "today", $"companies/{to.CompanyId}/timeline", "activities", "replies/news", "auth/me" })
        {
            var text = await sam.Api.Http.GetStringAsync($"/api/v1/{url}");
            Assert.DoesNotContain("PrivateWords", text);
            Assert.DoesNotContain("PrivateSubject", text);
        }

        // Both are Ana's on the timeline, the email she sent and the one she got.
        var timeline = await sam.Api.GetAsync<JsonElement>($"/api/v1/companies/{to.CompanyId}/timeline");
        Assert.All(timeline.GetProperty("items").EnumerateArray(), a => Assert.Equal(ana.Id, a.GetProperty("byUserId").GetGuid()));
        Assert.Equal(2, timeline.GetProperty("items").GetArrayLength());
        Assert.Empty((await sam.Api.GetAsync<ReplyNewsListDto>("/api/v1/replies/news")).Items);

        // Her answer to it is no reason to ask her; a teammate's call in between is.
        var id = Assert.Single((await ana.Api.GetAsync<ReplyNewsListDto>("/api/v1/replies/news")).Items).Id;
        Assert.Null((await ana.Api.GetAsync<Check>($"/api/v1/messages/contact-check?personId={to.Id}&answersId={id}")).Text);
        await sam.Api.LogAsync(personId: to.Id);
        Assert.Contains("Sam called Odette today", (await ana.Api.GetAsync<Check>($"/api/v1/messages/contact-check?personId={to.Id}&answersId={id}")).Text);
    }

    [Fact]
    public async Task An_email_that_comes_back_at_once_does_not_put_anybody_in_charge()
    {
        var (sam, _) = await TeamAsync(_factory);
        await WithMailboxesAsync(_lab, sam);
        var company = await sam.Api.CreateCompanyAsync($"Co {Guid.NewGuid():N}");
        var to = await sam.Api.CreatePersonAsync("Odette Fenwick", company.Id, new { email = $"refused-{Guid.NewGuid():N}@x.example" });
        var sent = (await (await PostEmailAsync(sam.Api, to)).Content.ReadFromJsonAsync<EmailDto>())!;
        Assert.Equal(EmailStatus.Failed, sent.Status);
        Assert.Null((await sam.Api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{to.CompanyId}")).Company.InChargeUserId);
    }

    [Fact]
    public async Task With_one_user_there_is_only_the_question_there_always_was()
    {
        var sam = await SamAsync(_factory);
        await WithMailboxesAsync(_lab, sam);
        var to = await OdetteAsync(sam.Api);
        await sam.Api.LogAsync(personId: to.Id);
        Assert.Null((await CheckAsync(sam.Api, to)).Text);
        await sam.Api.Http.ExpectAsync(await PostEmailAsync(sam.Api, to), HttpStatusCode.OK);
        var asked = await ProblemAsync(await PostEmailAsync(sam.Api, to), HttpStatusCode.Conflict, "emailed_recently");
        Assert.Equal(("You emailed Odette today.", false), (asked.GetProperty("detail").GetString(), asked.GetProperty("team").GetBoolean()));
        await sam.Api.Http.ExpectAsync(await CopyAsync(sam.Api, to), HttpStatusCode.OK);
    }
}

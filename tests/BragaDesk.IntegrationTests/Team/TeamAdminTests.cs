using System.Net;
using System.Text.Json;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Application.Features.Team;
using BragaDesk.Application.Features.Today;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Email;
using Microsoft.Extensions.DependencyInjection;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;
using static BragaDesk.IntegrationTests.Team.TeamWorld;

namespace BragaDesk.IntegrationTests.Team;

/// <summary>Invites, roles, people who leave, and links for a new password.</summary>
public sealed class TeamAdminTests(EmailTests.Setup setup) : IClassFixture<EmailTests.Setup>
{
    private const string TeamUrl = "/api/v1/team";
    private readonly BragaDeskApiFactory _factory = setup.Factory;

    private static Task<TeamPageDto> PageAsync(Member who) => who.Api.GetAsync<TeamPageDto>(TeamUrl);

    private static Task<HttpResponseMessage> InviteRawAsync(Member who, string email, string role = "Member") =>
        who.Api.SendAsync(HttpMethod.Post, $"{TeamUrl}/invites", new { email, role });

    private static Task<InviteLinkDto> InviteAsync(Member who, string email, string role = "Member") =>
        who.Api.SendOkAsync<InviteLinkDto>(HttpMethod.Post, $"{TeamUrl}/invites", new { email, role });

    private Task<HttpResponseMessage> AuthAsync(string path, object body) => _factory.CreateBareClient().PostAsJsonAsync($"/api/v1/auth/{path}", body);

    private Task<HttpResponseMessage> AcceptAsync(string token, string name = "Ana", string password = AuthHttp.StrongPassword) =>
        AuthAsync("invite/accept", new { token, name, password });

    private static async Task DoAsync(Member who, HttpMethod method, string path, object? body = null) =>
        await who.Api.Http.ExpectAsync(await who.Api.SendAsync(method, $"{TeamUrl}/{path}", body), HttpStatusCode.NoContent);

    private static Task RemoveAsync(Member by, Member who, Guid? giveTo = null) => DoAsync(by, HttpMethod.Post, $"members/{who.Id}/remove", new { giveToUserId = giveTo });

    private static Task<HttpResponseMessage> RoleAsync(Member by, Member who, string role) => by.Api.SendAsync(HttpMethod.Put, $"{TeamUrl}/members/{who.Id}/role", new { role });

    private async Task AssertNotValidAsync(string token)
    {
        string? first = null;
        foreach (var path in new[] { "invite/open", "invite/accept", "reset/open", "reset" })
        {
            var problem = await ProblemAsync(await AuthAsync(path, new { token, name = "X", password = AuthHttp.StrongPassword }), HttpStatusCode.NotFound, "auth.link_not_valid");
            first ??= problem.GetProperty("detail").GetString();
            Assert.Equal(AuthErrors.LinkNotValid.Message, problem.GetProperty("detail").GetString());
        }
    }

    // ---- The story ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Ana_is_invited_works_with_Sam_is_removed_and_stays_in_the_history()
    {
        var sam = await SamAsync(_factory);
        var ana = await JoinAsync(_factory, sam, "Ana");
        Assert.Equal(sam.Api.AccountId, ana.Api.AccountId);
        await WithMailboxesAsync(setup.Lab, sam, ana);

        // Both see each other's work.
        var hers = await ana.Api.CreateCompanyAsync("Cobblewick");
        await ana.Api.LogAsync(summary: "Anas call", companyId: hers.Id);
        await ana.Api.LogAsync(summary: "Alone", personId: (await ana.Api.CreatePersonAsync("Milo")).Id);
        var open = await ana.Api.CreateTaskAsync("Send the quote", companyId: hers.Id);
        var done = await ana.Api.CreateTaskAsync("Done long ago", companyId: hers.Id);
        await ana.Api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{done.Id}/complete");
        await sam.Api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "Sams note", companyId: hers.Id);
        Assert.Equal(2, (await ana.Api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/companies/{hers.Id}/timeline")).TotalCount);
        await ana.Api.SendOkAsync<JsonElement>(HttpMethod.Post, "/api/v1/today/skip", new { companyId = (await ana.Api.CreateCompanyAsync("Put off")).Id });

        var before = Assert.Single((await PageAsync(sam)).People, p => p.Id == ana.Id);
        Assert.Equal((2, 1), (before.Customers, before.OpenTasks));

        await RemoveAsync(sam, ana, giveTo: sam.Id);

        // Out at once, with the token she has and with the cookie.
        Assert.Equal(HttpStatusCode.Unauthorized, (await ana.Api.Http.GetAsync("/api/v1/companies")).StatusCode);
        await ProblemAsync(await AuthHttp.RefreshAsync(_factory.CreateBareClient(), ana.RefreshToken), HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
        await ProblemAsync(await AuthHttp.LoginAsync(_factory.CreateBareClient(), ana.Email), HttpStatusCode.Unauthorized, "auth.invalid_credentials");

        // Her customers and open tasks are Sam's. What she did stays hers, with her name.
        Assert.Equal(sam.Id, (await sam.Api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{hers.Id}")).Company.InChargeUserId);
        Assert.Equal(2, (await PageAsync(sam)).People.Single().Customers);
        Assert.Equal(sam.Id, (await sam.Api.GetAsync<TaskDto>($"/api/v1/tasks/{open.Id}")).AssignedToUserId);
        Assert.Equal(ana.Id, (await sam.Api.GetAsync<TaskDto>($"/api/v1/tasks/{done.Id}")).CompletedByUserId);
        var call = (await sam.Api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/companies/{hers.Id}/timeline")).Items.Single(a => a.Summary == "Anas call");
        Assert.Equal(ana.Id, call.ByUserId);
        var me = await sam.Api.GetAsync<MeDto>("/api/v1/auth/me");
        Assert.Equal(["Sam"], me.Team.Select(t => t.Name));
        Assert.Equal([(ana.Id, "Ana")], me.LeftTeam.Select(t => (t.Id, t.Name)));

        // Her password is gone and nobody reads the mailbox. Nothing can be given to her.
        Assert.Equal((null, 0), await _factory.QueryDbAsync(async db => (
            await db.Mailboxes.IgnoreQueryFilters().Where(m => m.UserId == ana.Id).Select(m => m.ProtectedPassword).SingleAsync(),
            await db.Snoozes.IgnoreQueryFilters().CountAsync(s => s.UserId == ana.Id))));
        await ProblemAsync(await sam.Api.SendAsync(HttpMethod.Put, $"/api/v1/companies/{hers.Id}/in-charge", new { userId = ana.Id }), HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(await sam.Api.SendAsync(HttpMethod.Put, $"/api/v1/tasks/{open.Id}/assigned-to", new { userId = ana.Id }), HttpStatusCode.NotFound, "not_found");
        Assert.Null((await sam.Api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{done.Id}/reopen")).AssignedToUserId);

        // And back: the old password, no mailbox password, and nothing of what was given away.
        Assert.Equal(["Ana"], (await PageAsync(sam)).Left!.Select(p => p.Name));
        await DoAsync(sam, HttpMethod.Post, $"members/{ana.Id}/bring-back");
        var login = await AuthHttp.LoginAsync(_factory.CreateBareClient(), ana.Email);
        login.EnsureSuccessStatusCode();
        var back = CrmApi.ForToken(_factory, await AuthHttp.AccessTokenAsync(login), sam.Api.AccountId);
        Assert.Equal(2, (await back.GetAsync<MeDto>("/api/v1/auth/me")).Team.Count);
        Assert.Equal(1, (await back.GetAsync<JsonElement>("/api/v1/mailbox")).GetProperty("state").GetInt32()); // not connected
        await ProblemAsync(await back.SendAsync(HttpMethod.Post, "/api/v1/mailbox/check"), HttpStatusCode.Conflict, "mailbox_not_connected");
    }

    [Fact]
    public async Task Given_to_nobody_and_all_or_nothing()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var company = await ana.Api.CreateCompanyAsync();
        await ana.Api.LogAsync(companyId: company.Id);
        var task = await ana.Api.CreateTaskAsync();

        // Somebody of another account, herself, or nobody we know: refused, and nothing at all has happened.
        var stranger = await SamAsync(_factory, "Other Co");
        foreach (var to in new[] { stranger.Id, ana.Id, Guid.NewGuid() })
        {
            await ProblemAsync(await sam.Api.SendAsync(HttpMethod.Post, $"{TeamUrl}/members/{ana.Id}/remove", new { giveToUserId = to }), HttpStatusCode.NotFound, "not_found");
        }

        Assert.Equal(ana.Id, (await ana.Api.GetAsync<TaskDto>($"/api/v1/tasks/{task.Id}")).AssignedToUserId);

        await RemoveAsync(sam, ana);
        Assert.Null((await sam.Api.GetAsync<TaskDto>($"/api/v1/tasks/{task.Id}")).AssignedToUserId);
        Assert.Null((await sam.Api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{company.Id}")).Company.InChargeUserId);
    }

    [Fact]
    public async Task A_removed_mailbox_is_not_read_and_her_replies_stay_private()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await WithMailboxesAsync(setup.Lab, sam, ana);
        var to = await OdetteAsync(ana.Api);
        (await PostEmailAsync(ana.Api, to)).EnsureSuccessStatusCode();
        var received = ReceivedEmail.Create(
            sam.Api.AccountId, ana.Id, $"{Guid.NewGuid():N}@x.example", MailKind.Reply, DateTime.UtcNow, "Odette", to.Email!, "Re: Hello", null,
            MailText.Empty with { NewText = "Private words" });
        received.BelongsTo(to.CompanyId, to.Id);
        await _factory.SeedAsync(received);
        Assert.Equal(HttpStatusCode.OK, (await ana.Api.Http.GetAsync($"/api/v1/replies/{received.Id}")).StatusCode);

        await RemoveAsync(sam, ana, sam.Id);
        await ProblemAsync(await sam.Api.Http.GetAsync($"/api/v1/replies/{received.Id}"), HttpStatusCode.NotFound, "not_found");
        Assert.DoesNotContain("Private words", await sam.Api.Http.GetStringAsync("/api/v1/today") + await sam.Api.Http.GetStringAsync("/api/v1/activities"));

        // Even if a password were still there (saved in the very moment she was removed), the round leaves her mailbox alone.
        await _factory.QueryDbAsync(db => db.Mailboxes.IgnoreQueryFilters().Where(m => m.UserId == ana.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.ProtectedPassword, "x")));
        using var scope = _factory.Services.CreateScope();
        var readers = await scope.ServiceProvider.GetRequiredService<Application.Interfaces.IReplyStore>().GetReadersAsync(CancellationToken.None);
        Assert.Contains(readers, r => r.UserId == sam.Id);
        Assert.DoesNotContain(readers, r => r.UserId == ana.Id);
    }

    // ---- Links ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_invite_decides_the_account_the_email_and_the_role_whatever_the_request_says()
    {
        var sam = await SamAsync(_factory, "Rivera Painting");
        var other = await SamAsync(_factory, "Other Co");
        var email = AuthHttp.NewEmail();
        var invite = await InviteAsync(sam, email);

        var open = await (await AuthAsync("invite/open", new { token = invite.Token })).Content.ReadFromJsonAsync<OpenInviteDto>();
        Assert.Equal(new OpenInviteDto("Rivera Painting", "Sam", email, "Member", false), open);

        var joined = await AuthAsync("invite/accept", new
        {
            token = invite.Token, name = " Ana ", password = AuthHttp.StrongPassword, email = "else@example.test", role = "Owner", accountId = other.Api.AccountId,
        });
        joined.EnsureSuccessStatusCode();
        var me = await CrmApi.ForToken(_factory, await AuthHttp.AccessTokenAsync(joined), default).GetAsync<MeDto>("/api/v1/auth/me");
        Assert.Equal((email, "Ana", sam.Api.AccountId, "Member"), (me.Email, me.Name, me.AccountId, me.Role));
        Assert.False(me.IntroductionSeen);
        Assert.Empty((await PageAsync(sam)).Invites!);
        await AssertNotValidAsync(invite.Token); // once
    }

    [Fact]
    public async Task Old_cancelled_replaced_used_and_invented_links_all_get_the_same_answer()
    {
        var sam = await SamAsync(_factory);
        await AssertNotValidAsync("invented");
        await AssertNotValidAsync(string.Empty);
        await AssertNotValidAsync(new string('x', 5000));

        var cancelled = await InviteAsync(sam, AuthHttp.NewEmail());
        await DoAsync(sam, HttpMethod.Delete, $"invites/{cancelled.Invite.Id}");
        await AssertNotValidAsync(cancelled.Token);
        await ProblemAsync(await sam.Api.SendAsync(HttpMethod.Post, $"{TeamUrl}/invites/{cancelled.Invite.Id}/new-link"), HttpStatusCode.NotFound, "not_found");

        var replaced = await InviteAsync(sam, AuthHttp.NewEmail());
        var again = await sam.Api.SendOkAsync<InviteLinkDto>(HttpMethod.Post, $"{TeamUrl}/invites/{replaced.Invite.Id}/new-link");
        await AssertNotValidAsync(replaced.Token);
        Assert.Equal(HttpStatusCode.OK, (await AuthAsync("invite/open", new { token = again.Token })).StatusCode);

        // A link for one thing is no link for the other.
        await ProblemAsync(await AuthAsync("reset/open", new { token = again.Token }), HttpStatusCode.NotFound, "auth.link_not_valid");

        // A weak password uses nothing up.
        await ProblemAsync(await AcceptAsync(again.Token, password: "short"), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(again.Token)).StatusCode);
    }

    [Fact]
    public async Task An_invite_lasts_7_days_and_a_reset_link_24_hours()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var now = new DateTime(2027, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        try
        {
            _factory.Clock.Set(now);
            var invite = await InviteAsync(sam, AuthHttp.NewEmail());
            var reset = await sam.Api.SendOkAsync<ResetLinkDto>(HttpMethod.Post, $"{TeamUrl}/members/{ana.Id}/reset-link");
            Assert.Equal((now.AddDays(7), now.AddHours(24)), (invite.Invite.ExpiresUtc, reset.ExpiresUtc));

            _factory.Clock.Set(now.AddHours(24).AddSeconds(-1));
            Assert.Equal(HttpStatusCode.OK, (await AuthAsync("reset/open", new { token = reset.Token })).StatusCode);
            _factory.Clock.Set(now.AddHours(24));
            await AssertNotValidAsync(reset.Token);

            _factory.Clock.Set(now.AddDays(7).AddSeconds(-1));
            Assert.Equal(HttpStatusCode.OK, (await AuthAsync("invite/open", new { token = invite.Token })).StatusCode);
            _factory.Clock.Set(now.AddDays(7));
            await AssertNotValidAsync(invite.Token);

            // It stays in the list as too old, and inviting the same person again uses it.
            Assert.True(Assert.Single((await PageAsync(sam)).Invites!).IsExpired);
            var again = await InviteAsync(sam, invite.Invite.Email.ToUpperInvariant(), "Owner");
            Assert.Equal((invite.Invite.Id, "Owner", false), (again.Invite.Id, again.Invite.Role, again.Invite.IsExpired));
        }
        finally
        {
            _factory.Clock.Reset();
        }
    }

    [Fact]
    public async Task An_email_that_has_a_user_is_said_only_to_whoever_has_the_link()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var elsewhere = await JoinAsync(_factory, await SamAsync(_factory, "Other Co"), "Rosa");

        // Sam learns nothing about Rosa, and a wrong link doesn't tell either.
        var invite = await InviteAsync(sam, elsewhere.Email);
        await AssertNotValidAsync("invented");
        Assert.True((await (await AuthAsync("invite/open", new { token = invite.Token })).Content.ReadFromJsonAsync<OpenInviteDto>())!.EmailTaken);
        await ProblemAsync(await AcceptAsync(invite.Token), HttpStatusCode.Conflict, "auth.email_taken");
        Assert.Equal("Other Co", (await elsewhere.Api.GetAsync<MeDto>("/api/v1/auth/me")).AccountName);

        // Their own team is another matter.
        await ProblemAsync(await InviteRawAsync(sam, ana.Email.ToUpperInvariant()), HttpStatusCode.Conflict, "already_on_team");
        await ProblemAsync(await InviteRawAsync(sam, elsewhere.Email), HttpStatusCode.Conflict, "already_invited");
        await RemoveAsync(sam, ana);
        await ProblemAsync(await InviteRawAsync(sam, ana.Email), HttpStatusCode.Conflict, "already_on_team");
        await ProblemAsync(await InviteRawAsync(sam, "no address"), HttpStatusCode.UnprocessableEntity, "validation_failed");
        await ProblemAsync(await InviteRawAsync(sam, AuthHttp.NewEmail(), "Boss"), HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Fact]
    public async Task At_most_25_people_open_invites_included()
    {
        var sam = await SamAsync(_factory);
        var ana = await JoinAsync(_factory, sam, "Ana");
        await RemoveAsync(sam, ana);
        var last = await InviteAsync(sam, AuthHttp.NewEmail());
        for (var i = 0; i < 23; i++)
        {
            await InviteAsync(sam, AuthHttp.NewEmail());
        }

        await ProblemAsync(await InviteRawAsync(sam, AuthHttp.NewEmail()), HttpStatusCode.Conflict, "team_full");
        await ProblemAsync(await sam.Api.SendAsync(HttpMethod.Post, $"{TeamUrl}/members/{ana.Id}/bring-back"), HttpStatusCode.Conflict, "team_full");

        // An invited person has their place already, and a cancelled invite frees one.
        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(last.Token)).StatusCode);
        await DoAsync(sam, HttpMethod.Delete, $"invites/{(await PageAsync(sam)).Invites![0].Id}");
        await DoAsync(sam, HttpMethod.Post, $"members/{ana.Id}/bring-back");
        await ProblemAsync(await InviteRawAsync(sam, AuthHttp.NewEmail()), HttpStatusCode.Conflict, "team_full");
    }

    [Fact]
    public async Task Of_two_people_with_the_same_link_at_the_same_moment_one_joins()
    {
        var sam = await SamAsync(_factory);
        for (var round = 0; round < 5; round++)
        {
            var invite = await InviteAsync(sam, AuthHttp.NewEmail());
            var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => AcceptAsync(invite.Token, $"Ana {i}")));
            Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
            Assert.Equal(3, answers.Count(a => a.StatusCode == HttpStatusCode.NotFound));
        }

        Assert.Equal(6, (await PageAsync(sam)).People.Count);
    }

    [Fact]
    public async Task Tokens_are_stored_as_hashes_and_never_in_a_list()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var invite = await InviteAsync(sam, AuthHttp.NewEmail());
        var reset = await sam.Api.SendOkAsync<ResetLinkDto>(HttpMethod.Post, $"{TeamUrl}/members/{ana.Id}/reset-link");
        foreach (var token in new[] { invite.Token, reset.Token })
        {
            Assert.Equal(43, token.Length); // 32 random bytes in base64url: 256 bits
            var hash = RefreshTokenHasher.Hash(token);
            Assert.DoesNotContain(token, await sam.Api.Http.GetStringAsync(TeamUrl));
            Assert.DoesNotContain(hash, await sam.Api.Http.GetStringAsync(TeamUrl), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(1, await _factory.QueryDbAsync(db => db.TeamLinks.IgnoreQueryFilters().CountAsync(l => l.TokenHash == hash)));
            Assert.DoesNotContain(token, await _factory.QueryDbAsync(async db =>
                JsonSerializer.Serialize(await db.TeamLinks.IgnoreQueryFilters().Where(l => l.AccountId == sam.Api.AccountId).ToListAsync())));
        }
    }

    // ---- Roles ----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_member_sees_names_and_roles_only()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await InviteAsync(sam, "secret@example.test");
        await RemoveAsync(sam, await JoinAsync(_factory, sam, "Rosa"));

        var page = await PageAsync(ana);
        Assert.Equal([new TeamPersonDto(ana.Id, "Ana", "Member"), new TeamPersonDto(sam.Id, "Sam", "Owner")], page.People);
        Assert.Null(page.Invites);
        Assert.Null(page.Left);
        Assert.DoesNotContain("@", await ana.Api.Http.GetStringAsync(TeamUrl));
    }

    [Fact]
    public async Task A_role_counts_on_the_next_request_with_the_old_token()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await ProblemAsync(await InviteRawAsync(ana, AuthHttp.NewEmail()), HttpStatusCode.Forbidden, "owner_only");
        Assert.Equal(HttpStatusCode.NoContent, (await RoleAsync(sam, ana, "Owner")).StatusCode);
        var byAna = await InviteAsync(ana, AuthHttp.NewEmail(), "Owner");

        // What a former manager handed out stops working with the role.
        Assert.Equal(HttpStatusCode.NoContent, (await RoleAsync(sam, ana, "Member")).StatusCode);
        await ProblemAsync(await InviteRawAsync(ana, AuthHttp.NewEmail()), HttpStatusCode.Forbidden, "owner_only");
        await AssertNotValidAsync(byAna.Token);
    }

    [Fact]
    public async Task A_member_deletes_only_what_they_wrote_and_a_manager_everything()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var company = await sam.Api.CreateCompanyAsync();
        var (hers, his) = (await ana.Api.LogAsync(companyId: company.Id), await sam.Api.LogAsync(companyId: company.Id));
        var (herTask, hisTask) = (await ana.Api.CreateTaskAsync(), await sam.Api.CreateTaskAsync());
        await sam.Api.SendOkAsync<TaskDto>(HttpMethod.Put, $"/api/v1/tasks/{hisTask.Id}/assigned-to", new { userId = ana.Id });

        await ProblemAsync(await ana.Api.SendAsync(HttpMethod.Delete, $"/api/v1/activities/{his.Id}"), HttpStatusCode.Forbidden, "not_yours");
        await ProblemAsync(await ana.Api.SendAsync(HttpMethod.Delete, $"/api/v1/tasks/{hisTask.Id}"), HttpStatusCode.Forbidden, "not_yours"); // given to her, written by him
        Assert.Equal(HttpStatusCode.NoContent, (await ana.Api.SendAsync(HttpMethod.Delete, $"/api/v1/activities/{hers.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ana.Api.SendAsync(HttpMethod.Delete, $"/api/v1/tasks/{herTask.Id}")).StatusCode);

        var another = await ana.Api.LogAsync(companyId: company.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await sam.Api.SendAsync(HttpMethod.Delete, $"/api/v1/activities/{another.Id}")).StatusCode);
    }

    [Fact]
    public async Task There_is_always_a_manager_and_nobody_removes_themselves()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await ProblemAsync(await RoleAsync(sam, sam, "Member"), HttpStatusCode.Conflict, "last_manager");
        await ProblemAsync(await sam.Api.SendAsync(HttpMethod.Post, $"{TeamUrl}/members/{sam.Id}/remove", new { }), HttpStatusCode.Conflict, "not_yourself");
        (await RoleAsync(sam, ana, "Owner")).EnsureSuccessStatusCode();
        (await RoleAsync(sam, sam, "Member")).EnsureSuccessStatusCode();
        await ProblemAsync(await RoleAsync(ana, ana, "Member"), HttpStatusCode.Conflict, "last_manager");
    }

    [Theory]
    [InlineData("remove each other")]
    [InlineData("demote each other")]
    [InlineData("step down")]
    public async Task Two_managers_at_the_same_moment_leave_one(string how)
    {
        for (var round = 0; round < 5; round++)
        {
            var (sam, ana) = await TeamAsync(_factory);
            (await RoleAsync(sam, ana, "Owner")).EnsureSuccessStatusCode();
            Task<HttpResponseMessage> Act(Member by, Member other) => how switch
            {
                "remove each other" => by.Api.SendAsync(HttpMethod.Post, $"{TeamUrl}/members/{other.Id}/remove", new { giveToUserId = by.Id }),
                "demote each other" => RoleAsync(by, other, "Member"),
                _ => RoleAsync(by, by, "Member"),
            };
            var answers = await Task.WhenAll(Act(sam, ana), Act(ana, sam));
            Assert.Single(answers, a => a.StatusCode == HttpStatusCode.NoContent);
            Assert.Equal(1, await _factory.QueryDbAsync(db => db.Users.CountAsync(u =>
                u.AccountId == sam.Api.AccountId && u.DeactivatedUtc == null
                && db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == Infrastructure.Persistence.Configurations.RoleConfiguration.OwnerRoleId))));
        }
    }

    [Fact]
    public async Task A_link_a_removed_manager_kept_does_not_bring_them_back()
    {
        var (sam, ana) = await TeamAsync(_factory);
        (await RoleAsync(sam, ana, "Owner")).EnsureSuccessStatusCode();
        var kept = await InviteAsync(ana, AuthHttp.NewEmail(), "Owner");
        await RemoveAsync(sam, ana);
        await AssertNotValidAsync(kept.Token);
        Assert.Empty((await PageAsync(sam)).Invites!);
    }

    // ---- Passwords -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_reset_link_sets_another_password_once_and_ends_every_session()
    {
        const string next = "An0ther-Horse-Battery";
        var (sam, ana) = await TeamAsync(_factory);
        for (var i = 0; i < 5; i++)
        {
            await AuthHttp.LoginAsync(_factory.CreateBareClient(), ana.Email, "wrong"); // locked out, as people who forgot are
        }

        var first = await sam.Api.SendOkAsync<ResetLinkDto>(HttpMethod.Post, $"{TeamUrl}/members/{ana.Id}/reset-link");
        var link = await sam.Api.SendOkAsync<ResetLinkDto>(HttpMethod.Post, $"{TeamUrl}/members/{ana.Id}/reset-link");
        await AssertNotValidAsync(first.Token);
        Assert.NotNull((await PageAsync(sam)).People.Single(p => p.Id == ana.Id).ResetLinkExpiresUtc);
        Assert.Equal(new OpenResetDto("Ana", ana.Email), await (await AuthAsync("reset/open", new { token = link.Token })).Content.ReadFromJsonAsync<OpenResetDto>());

        // A weak one is refused and changes nothing: not the password, not the link.
        await ProblemAsync(await AuthAsync("reset", new { token = link.Token, password = "short" }), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(await _factory.QueryDbAsync(db => db.Users.AnyAsync(u => u.Id == ana.Id && u.PasswordHash != null)));

        var done = await AuthAsync("reset", new { token = link.Token, password = next });
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.NotNull(AuthHttp.RefreshTokenFrom(done));
        await AssertNotValidAsync(link.Token);
        await ProblemAsync(await AuthHttp.RefreshAsync(_factory.CreateBareClient(), ana.RefreshToken), HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await AuthHttp.LoginAsync(_factory.CreateBareClient(), ana.Email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AuthHttp.LoginAsync(_factory.CreateBareClient(), ana.Email, next)).StatusCode);
    }

    [Fact]
    public async Task A_reset_link_is_for_members_and_ends_with_a_role_a_removal_or_a_new_password()
    {
        var (sam, ana) = await TeamAsync(_factory);
        Task<HttpResponseMessage> Link(Member who) => sam.Api.SendAsync(HttpMethod.Post, $"{TeamUrl}/members/{who.Id}/reset-link");
        async Task<string> TokenAsync() => (await (await Link(ana)).Content.ReadFromJsonAsync<ResetLinkDto>())!.Token;
        await ProblemAsync(await Link(sam), HttpStatusCode.Conflict, "members_only");

        var token = await TokenAsync();
        await DoAsync(sam, HttpMethod.Delete, $"members/{ana.Id}/reset-link");
        await AssertNotValidAsync(token);

        token = await TokenAsync();
        await ana.Api.Http.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = AuthHttp.StrongPassword, newPassword = "An0ther-Horse-Battery" });
        await AssertNotValidAsync(token);

        token = await TokenAsync();
        (await RoleAsync(sam, ana, "Owner")).EnsureSuccessStatusCode();
        await AssertNotValidAsync(token);
        await ProblemAsync(await Link(ana), HttpStatusCode.Conflict, "members_only");
        (await RoleAsync(sam, ana, "Member")).EnsureSuccessStatusCode();
        await AssertNotValidAsync(token); // not even when she is a member again

        token = await TokenAsync();
        await RemoveAsync(sam, ana);
        await AssertNotValidAsync(token);
        await ProblemAsync(await Link(ana), HttpStatusCode.NotFound, "not_found");
    }

    // ---- Another account ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Another_account_never_sees_uses_or_changes_anything_of_the_team()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var invite = await InviteAsync(sam, AuthHttp.NewEmail());
        var rosa = await JoinAsync(_factory, sam, "Rosa");
        await RemoveAsync(sam, rosa);
        var stranger = await SamAsync(_factory, "Other Co");

        Assert.DoesNotContain(ana.Email, await stranger.Api.Http.GetStringAsync(TeamUrl));
        Assert.Empty((await PageAsync(stranger)).Invites!);
        (HttpMethod, string, object?)[] tries =
        [
            (HttpMethod.Post, $"invites/{invite.Invite.Id}/new-link", null),
            (HttpMethod.Delete, $"invites/{invite.Invite.Id}", null),
            (HttpMethod.Put, $"members/{ana.Id}/role", new { role = "Owner" }),
            (HttpMethod.Post, $"members/{ana.Id}/remove", new { giveToUserId = stranger.Id }),
            (HttpMethod.Post, $"members/{ana.Id}/reset-link", null),
            (HttpMethod.Delete, $"members/{ana.Id}/reset-link", null),
            (HttpMethod.Post, $"members/{rosa.Id}/bring-back", null),
        ];
        foreach (var (method, path, body) in tries)
        {
            await ProblemAsync(await stranger.Api.SendAsync(method, $"{TeamUrl}/{path}", body), HttpStatusCode.NotFound, "not_found");
        }

        Assert.Equal(HttpStatusCode.OK, (await AuthAsync("invite/open", new { token = invite.Token })).StatusCode); // still works
        Assert.Equal(HttpStatusCode.OK, (await ana.Api.Http.GetAsync("/api/v1/today")).StatusCode);
    }

    // ---- Afterwards ----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task What_somebody_who_left_did_is_never_hidden_and_never_puts_them_in_charge()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var rosa = await JoinAsync(_factory, sam, "Rosa");
        var company = await sam.Api.CreateCompanyAsync("Cobblewick");
        await ana.Api.LogAsync(ActivityType.Call, ActivityDirection.Inbound, "They called", companyId: company.Id);
        await RemoveAsync(sam, ana);

        // The reply was for Ana. Now it is everybody's, with her name.
        foreach (var who in new[] { sam, rosa })
        {
            var item = Assert.Single((await who.Api.GetAsync<TodayDto>("/api/v1/today")).Items);
            Assert.Contains("Ana", item.Reasons[0].Text);
        }

        // Asked before contacting somebody Ana called a moment ago.
        var other = await sam.Api.CreateCompanyAsync("Larch");
        await _factory.SeedAsync(Activity.Create(sam.Api.AccountId, ActivityType.Call, ActivityDirection.Outbound, DateTime.UtcNow, "x", other.Id, byUserId: ana.Id));
        Assert.Contains("Ana", (await sam.Api.GetAsync<JsonElement>($"/api/v1/messages/contact-check?companyId={other.Id}")).GetProperty("text").GetString());
    }
}

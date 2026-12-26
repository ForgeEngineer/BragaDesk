using BragaDesk.Application.Behaviors;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.AccountSettings;
using BragaDesk.Application.Features.Companies.Commands.CreateCompany;
using BragaDesk.Application.Features.Companies.Queries.GetCompanies;
using BragaDesk.Application.Features.Deals.Commands;
using BragaDesk.Application.Features.People.Commands;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;
using FluentValidation;

namespace BragaDesk.UnitTests.Application.Validators;

/// <summary>The validators turn bad input into 422s before any domain guard can throw.</summary>
public sealed class CrmValidatorTests
{
    // ---- Companies --------------------------------------------------------------------------------------------

    [Fact]
    public void Company_create_accepts_a_minimal_valid_company()
    {
        AssertValid(new CreateCompanyCommandValidator(), new CreateCompanyCommand("Acme", null, null, null, null, null, null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Company_create_requires_a_name(string? name)
    {
        AssertInvalid(new CreateCompanyCommandValidator(), new CreateCompanyCommand(name, null, null, null, null, null, null), "Name");
    }

    [Fact]
    public void Company_create_checks_lengths_after_trimming()
    {
        var justRight = "  " + new string('a', FieldLengths.Name) + "  ";
        AssertValid(new CreateCompanyCommandValidator(), new CreateCompanyCommand(justRight, null, null, null, null, null, null));
        AssertInvalid(
            new CreateCompanyCommandValidator(),
            new CreateCompanyCommand(new string('a', FieldLengths.Name + 1), null, null, null, null, null, null),
            "Name");
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("a@b")]
    [InlineData("a b@c.example")]
    [InlineData("a@@c.example")]
    public void Company_create_rejects_implausible_emails(string email)
    {
        AssertInvalid(new CreateCompanyCommandValidator(), new CreateCompanyCommand("Acme", null, null, email, null, null, null), "Email");
    }

    [Fact]
    public void Company_create_rejects_undefined_enums()
    {
        AssertInvalid(new CreateCompanyCommandValidator(), new CreateCompanyCommand("Acme", null, null, null, null, null, null, Status: 0), "Status");
        AssertInvalid(new CreateCompanyCommandValidator(), new CreateCompanyCommand("Acme", null, null, null, null, null, null, Source: (Source)99), "Source");
    }

    [Fact]
    public void Tags_count_after_normalization()
    {
        // 25 raw tags, but only 20 distinct once trimmed and lower-cased: allowed.
        var tags = Enumerable.Range(0, 20).Select(i => $"tag{i}").Concat(Enumerable.Range(0, 5).Select(i => $" TAG{i} ")).ToList();
        AssertValid(new CreateCompanyCommandValidator(), new CreateCompanyCommand("Acme", null, null, null, null, null, null, Tags: tags));

        var tooMany = Enumerable.Range(0, TagRules.MaxCount + 1).Select(i => $"t{i}").ToList();
        AssertInvalid(new CreateCompanyCommandValidator(), new CreateCompanyCommand("Acme", null, null, null, null, null, null, Tags: tooMany), "Tags");

        AssertInvalid(new SetPersonTagsCommandValidator(), new SetPersonTagsCommand(Guid.NewGuid(), [new string('x', TagRules.MaxLength + 1)]), "Tags");
    }

    [Fact]
    public void List_query_allows_only_known_sort_fields_and_defined_filters()
    {
        var validator = new GetCompaniesQueryValidator();
        AssertValid(validator, new GetCompaniesQuery(new PaginationRequest { SortBy = "UPDATEDUTC" }));
        AssertInvalid(validator, new GetCompaniesQuery(new PaginationRequest { SortBy = "password" }), "sortBy");
        AssertInvalid(validator, new GetCompaniesQuery(new PaginationRequest(), new() { Status = (RelationshipStatus)42 }), "status");
    }

    // ---- People -----------------------------------------------------------------------------------------------

    [Fact]
    public void Person_create_rejects_an_empty_company_id_but_allows_none()
    {
        AssertValid(new CreatePersonCommandValidator(), new CreatePersonCommand("Mike", null, null, null, null));
        AssertInvalid(new CreatePersonCommandValidator(), new CreatePersonCommand("Mike", null, null, null, null, Guid.Empty), "CompanyId");
    }

    // ---- Deals ------------------------------------------------------------------------------------------------

    [Fact]
    public void Deal_create_needs_a_company_or_a_person()
    {
        AssertInvalid(new CreateDealCommandValidator(), new CreateDealCommand("Deal", null, null), "CompanyId");
        AssertValid(new CreateDealCommandValidator(), new CreateDealCommand("Deal", null, Guid.NewGuid()));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("12500.5")]
    [InlineData("12500.50")]
    [InlineData("9999999999999999.99")]
    public void Deal_value_accepts_non_negative_amounts_with_two_decimals(string value)
    {
        AssertValid(new CreateDealCommandValidator(), new CreateDealCommand("Deal", Guid.NewGuid(), null, Value: decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("-0.01")]
    [InlineData("10.005")]
    [InlineData("10000000000000000")]
    public void Deal_value_rejects_negative_too_precise_or_too_large(string value)
    {
        AssertInvalid(
            new CreateDealCommandValidator(),
            new CreateDealCommand("Deal", Guid.NewGuid(), null, Value: decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)),
            "Value");
    }

    [Theory]
    [InlineData(DealStage.Won)]
    [InlineData(DealStage.Lost)]
    [InlineData((DealStage)0)]
    public void Closed_or_undefined_stages_are_rejected_where_an_open_stage_is_needed(DealStage stage)
    {
        AssertInvalid(new CreateDealCommandValidator(), new CreateDealCommand("Deal", Guid.NewGuid(), null, stage), "Stage");
        AssertInvalid(new MoveDealStageCommandValidator(), new MoveDealStageCommand(Guid.NewGuid(), stage), "Stage");
        AssertInvalid(new ReopenDealCommandValidator(), new ReopenDealCommand(Guid.NewGuid(), stage), "Stage");
    }

    [Fact]
    public void Lost_reason_is_optional_but_bounded()
    {
        AssertValid(new MarkDealLostCommandValidator(), new MarkDealLostCommand(Guid.NewGuid(), null));
        AssertInvalid(new MarkDealLostCommandValidator(), new MarkDealLostCommand(Guid.NewGuid(), new string('r', FieldLengths.Reason + 1)), "Reason");
    }

    // ---- Activities -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(ActivityType.Note, ActivityDirection.Internal, true)]
    [InlineData(ActivityType.Note, ActivityDirection.Outbound, false)]
    [InlineData(ActivityType.Call, ActivityDirection.Outbound, true)]
    [InlineData(ActivityType.Email, ActivityDirection.Inbound, true)]
    [InlineData(ActivityType.Meeting, ActivityDirection.Internal, false)]
    [InlineData(ActivityType.LinkedInMessage, ActivityDirection.Internal, false)]
    public void Notes_are_internal_and_everything_else_is_inbound_or_outbound(ActivityType type, ActivityDirection direction, bool valid)
    {
        var command = new LogActivityCommand(type, direction, "Summary", CompanyId: Guid.NewGuid());

        if (valid)
        {
            AssertValid(new LogActivityCommandValidator(), command);
        }
        else
        {
            AssertInvalid(new LogActivityCommandValidator(), command, "Direction");
        }
    }

    [Fact]
    public void Activity_needs_a_link_and_a_summary()
    {
        AssertInvalid(new LogActivityCommandValidator(), new LogActivityCommand(ActivityType.Call, ActivityDirection.Outbound, "x"), "CompanyId");
        AssertInvalid(new LogActivityCommandValidator(), new LogActivityCommand(ActivityType.Call, ActivityDirection.Outbound, " ", DealId: Guid.NewGuid()), "Summary");
    }

    [Fact]
    public void Activity_range_must_run_forward()
    {
        var from = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        AssertInvalid(new GetActivitiesQueryValidator(), new GetActivitiesQuery(new PaginationRequest(), new() { From = from, To = from }), "to");
        AssertValid(new GetActivitiesQueryValidator(), new GetActivitiesQuery(new PaginationRequest(), new() { From = from, To = from.AddDays(1) }));
    }

    // ---- Tasks ------------------------------------------------------------------------------------------------

    [Fact]
    public void Task_create_needs_a_title_and_no_links()
    {
        AssertValid(new CreateTaskCommandValidator(), new CreateTaskCommand("Renew license"));
        AssertInvalid(new CreateTaskCommandValidator(), new CreateTaskCommand(""), "Title");
        AssertInvalid(new CreateTaskCommandValidator(), new CreateTaskCommand("x", DealId: Guid.Empty), "DealId");
    }

    [Fact]
    public void Task_due_range_must_not_run_backwards()
    {
        AssertInvalid(
            new GetTasksQueryValidator(),
            new GetTasksQuery(new PaginationRequest(), new() { DueFrom = new DateOnly(2027, 2, 1), DueTo = new DateOnly(2027, 1, 1) }),
            "dueTo");
    }

    // ---- Account settings -------------------------------------------------------------------------------------

    [Fact]
    public void Settings_accept_the_defaults_and_the_range_edges()
    {
        var validator = new UpdateAccountSettingsCommandValidator();
        AssertValid(validator, new UpdateAccountSettingsCommand(
            AccountDefaults.TimeZoneId, AccountDefaults.FollowUpCadenceDays, AccountDefaults.FollowUpMaxAttempts, AccountDefaults.StaleDealDays));
        AssertValid(validator, new UpdateAccountSettingsCommand(
            "Asia/Tokyo", AccountDefaults.FollowUpCadenceDaysMin, AccountDefaults.FollowUpMaxAttemptsMax, AccountDefaults.StaleDealDaysMax));
    }

    [Fact]
    public void Settings_reject_windows_zone_ids_and_out_of_range_numbers()
    {
        var validator = new UpdateAccountSettingsCommandValidator();
        AssertInvalid(validator, new UpdateAccountSettingsCommand("Eastern Standard Time", 7, 3, 14), "TimeZoneId");
        AssertInvalid(validator, new UpdateAccountSettingsCommand("America/New_York", AccountDefaults.FollowUpCadenceDaysMax + 1, 3, 14), "FollowUpCadenceDays");
        AssertInvalid(validator, new UpdateAccountSettingsCommand("America/New_York", 7, AccountDefaults.FollowUpMaxAttemptsMin - 1, 14), "FollowUpMaxAttempts");
        AssertInvalid(validator, new UpdateAccountSettingsCommand("America/New_York", 7, 3, AccountDefaults.StaleDealDaysMin - 1), "StaleDealDays");
    }

    // ---- The behavior's camelCase keys -----------------------------------------------------------------------

    [Fact]
    public async Task Validation_behavior_reports_camelCase_field_keys()
    {
        var behavior = new ValidationBehavior<CreateDealCommand, Result<BragaDesk.Application.Features.Deals.DealDto>>([new CreateDealCommandValidator()]);

        var result = await behavior.Handle(new CreateDealCommand("", null, null), _ => throw new InvalidOperationException(), default);

        Assert.Contains("title", result.Error!.FieldErrors!.Keys);
        Assert.Contains("companyId", result.Error.FieldErrors.Keys);
    }

    private static void AssertValid<T>(IValidator<T> validator, T instance)
    {
        var result = validator.Validate(instance);
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.PropertyName}: {e.ErrorMessage}")));
    }

    private static void AssertInvalid<T>(IValidator<T> validator, T instance, string property)
    {
        var result = validator.Validate(instance);
        Assert.Contains(result.Errors, e => e.PropertyName == property);
    }
}

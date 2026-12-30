using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using BragaDesk.Domain.Places;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.AccountSettings;

/// <summary>Allowed range and default of one numeric setting (from <see cref="AccountDefaults"/>; the UI never hard-codes them).</summary>
public sealed record SettingRange(int Default, int Min, int Max);

/// <summary>As <see cref="SettingRange"/>, in US dollars.</summary>
public sealed record MoneyRange(decimal Default, decimal Min, decimal Max);

public sealed record AccountSettingLimits(
    string DefaultTimeZoneId,
    SettingRange FollowUpCadenceDays,
    SettingRange FollowUpMaxAttempts,
    SettingRange StaleDealDays,
    int AccountNameMaxLength,
    SettingRange DailyNewContacts,
    int PostalAddressMaxLength,
    MessageTemplateLimits Templates,
    MoneyRange AiDailyCapUsd,
    MoneyRange AiMonthlyCapUsd,
    int AboutMyWorkMaxLength,
    int NeverUseWordsMaxCount,
    int NeverUseWordMaxLength,
    int CaptureTextMaxLength,
    int DraftInstructionMaxLength,
    int WhatWeDoMaxLength,
    int WebsiteMaxLength,
    int OptOutSentenceMaxLength,
    string DefaultOptOutSentence,
    int StartingPlaceMaxLength,
    int ZipCodeMaxLength)
{
    public static AccountSettingLimits Current { get; } = new(
        AccountDefaults.TimeZoneId,
        new(AccountDefaults.FollowUpCadenceDays, AccountDefaults.FollowUpCadenceDaysMin, AccountDefaults.FollowUpCadenceDaysMax),
        new(AccountDefaults.FollowUpMaxAttempts, AccountDefaults.FollowUpMaxAttemptsMin, AccountDefaults.FollowUpMaxAttemptsMax),
        new(AccountDefaults.StaleDealDays, AccountDefaults.StaleDealDaysMin, AccountDefaults.StaleDealDaysMax),
        Account.NameMaxLength,
        new(AccountDefaults.DailyNewContacts, AccountDefaults.DailyNewContactsMin, AccountDefaults.DailyNewContactsMax),
        Account.PostalAddressMaxLength,
        new(MessageTemplate.NameMaxLength, MessageTemplate.SubjectMaxLength, MessageTemplate.BodyMaxLength, MessageText.Placeholders),
        new(AccountDefaults.AiDailyCapUsd, AccountDefaults.AiCapUsdMin, AccountDefaults.AiDailyCapUsdMax),
        new(AccountDefaults.AiMonthlyCapUsd, AccountDefaults.AiCapUsdMin, AccountDefaults.AiMonthlyCapUsdMax),
        AccountDefaults.AboutMyWorkMaxLength,
        AccountDefaults.NeverUseWordsMaxCount,
        AccountDefaults.NeverUseWordMaxLength,
        Activity.SummaryMaxLength,
        DraftMessageCommand.InstructionMaxLength,
        AccountDefaults.WhatWeDoMaxLength,
        FieldLengths.Url,
        AccountDefaults.OptOutSentenceMaxLength,
        AccountDefaults.OptOutSentence,
        AccountDefaults.StartingPlaceMaxLength,
        ZipCodes.MaxLength);
}

/// <summary>What the template form needs to know: the lengths, and the placeholders that exist.</summary>
public sealed record MessageTemplateLimits(int NameMaxLength, int SubjectMaxLength, int BodyMaxLength, IReadOnlyList<string> Placeholders);

/// <summary>The account's settings plus their defaults and ranges.</summary>
public sealed record AccountSettingsDto(
    string AccountName,
    string TimeZoneId,
    int FollowUpCadenceDays,
    int FollowUpMaxAttempts,
    int StaleDealDays,
    AccountSettingLimits Limits,
    int DailyNewContacts,
    IReadOnlyList<string> FocusTags,
    string? PostalAddress,
    bool AiEnabled,
    decimal AiDailyCapUsd,
    decimal AiMonthlyCapUsd,
    string? AboutMyWork,
    IReadOnlyList<string> NeverUseWords,
    string? WhatWeDo,
    string? Website,
    string OptOutSentence,
    string? StartingPlace,
    bool NewContactsNearestFirst);

// ---- Get ----------------------------------------------------------------------------------------------------------

/// <summary>Any signed-in user of the account may read the settings.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetAccountSettingsQuery : IRequest<Result<AccountSettingsDto>>;

public sealed class GetAccountSettingsQueryHandler(ITenantContext tenant, IAccountRepository accounts)
    : IRequestHandler<GetAccountSettingsQuery, Result<AccountSettingsDto>>
{
    public async Task<Result<AccountSettingsDto>> Handle(GetAccountSettingsQuery request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetAsync(accountId, cancellationToken) is not { } account)
        {
            return CrmErrors.NoAccount;
        }

        return AccountSettingsMapping.ToDto(account);
    }
}

// ---- Update -------------------------------------------------------------------------------------------------------

/// <summary>
/// Replaces the settings. The optional ones stay as they are when absent (an empty postal address or tag list clears it, an empty opt-out sentence brings back the default). Managers only.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("change these settings")]
public sealed record UpdateAccountSettingsCommand(
    string? TimeZoneId,
    int FollowUpCadenceDays,
    int FollowUpMaxAttempts,
    int StaleDealDays,
    string? AccountName = null,
    int? DailyNewContacts = null,
    IReadOnlyList<string?>? FocusTags = null,
    string? PostalAddress = null,
    bool? AiEnabled = null,
    decimal? AiDailyCapUsd = null,
    decimal? AiMonthlyCapUsd = null,
    string? AboutMyWork = null,
    IReadOnlyList<string?>? NeverUseWords = null,
    string? WhatWeDo = null,
    string? Website = null,
    string? OptOutSentence = null,
    string? StartingPlace = null,
    bool? NewContactsNearestFirst = null) : IRequest<Result<AccountSettingsDto>>, IMutatingCommand;

public sealed class UpdateAccountSettingsCommandValidator : AbstractValidator<UpdateAccountSettingsCommand>
{
    public UpdateAccountSettingsCommandValidator()
    {
        RuleFor(s => s.AccountName).RequiredText(Account.NameMaxLength).When(s => s.AccountName is not null);
        RuleFor(s => s.TimeZoneId)
            .Must(Account.IsKnownTimeZoneId)
            .WithMessage("{PropertyName} must be an IANA time zone such as America/New_York.");
        RuleFor(s => s.FollowUpCadenceDays)
            .InclusiveBetween(AccountDefaults.FollowUpCadenceDaysMin, AccountDefaults.FollowUpCadenceDaysMax);
        RuleFor(s => s.FollowUpMaxAttempts)
            .InclusiveBetween(AccountDefaults.FollowUpMaxAttemptsMin, AccountDefaults.FollowUpMaxAttemptsMax);
        RuleFor(s => s.StaleDealDays)
            .InclusiveBetween(AccountDefaults.StaleDealDaysMin, AccountDefaults.StaleDealDaysMax);
        RuleFor(s => s.DailyNewContacts)
            .InclusiveBetween(AccountDefaults.DailyNewContactsMin, AccountDefaults.DailyNewContactsMax);
        RuleFor(s => s.FocusTags).ValidTags();
        RuleFor(s => s.StartingPlace).OptionalText(AccountDefaults.StartingPlaceMaxLength);
        RuleFor(s => s.PostalAddress).OptionalText(Account.PostalAddressMaxLength);
        RuleFor(s => s.AiDailyCapUsd).Must(v => IsCap(v, AccountDefaults.AiDailyCapUsdMax)).WithMessage(CapMessage(AccountDefaults.AiDailyCapUsdMax));
        RuleFor(s => s.AiMonthlyCapUsd).Must(v => IsCap(v, AccountDefaults.AiMonthlyCapUsdMax)).WithMessage(CapMessage(AccountDefaults.AiMonthlyCapUsdMax));
        RuleFor(s => s.AboutMyWork).OptionalText(AccountDefaults.AboutMyWorkMaxLength);
        RuleFor(s => s.WhatWeDo).OptionalText(AccountDefaults.WhatWeDoMaxLength).Must(HasNoBraces).WithMessage(NoBraces);
        RuleFor(s => s.OptOutSentence).OptionalText(AccountDefaults.OptOutSentenceMaxLength).Must(HasNoBraces).WithMessage(NoBraces);
        RuleFor(s => s.Website).OptionalText(FieldLengths.Url)
            .Must(v => string.IsNullOrWhiteSpace(v) || IsWebsite(v.Trim())).WithMessage("Enter a website such as example.com.");
        RuleFor(s => s.NeverUseWords)
            .Must(w => Account.NormalizeWords(w).Count <= AccountDefaults.NeverUseWordsMaxCount)
            .WithMessage($"At most {AccountDefaults.NeverUseWordsMaxCount} words are allowed.")
            .Must(w => Account.NormalizeWords(w).All(x => x.Length <= AccountDefaults.NeverUseWordMaxLength))
            .WithMessage($"Each must be at most {AccountDefaults.NeverUseWordMaxLength} characters.");
    }

    private const string NoBraces = "Leave out { and }: they are only for templates.";

    private static bool HasNoBraces(string? text) => text is null || text.IndexOfAny(['{', '}']) < 0;

    // With or without https://, as it should read in a message.
    private static bool IsWebsite(string value) =>
        HasNoBraces(value) && value.Contains('.') && WebLink.IsHttpUrl(value.Contains("://", StringComparison.Ordinal) ? value : $"https://{value}");

    private static bool IsCap(decimal? value, decimal max) =>
        value is null || (value >= AccountDefaults.AiCapUsdMin && value <= max && decimal.Round(value.Value, 2) == value);

    private static string CapMessage(decimal max) => FormattableString.Invariant($"Enter an amount from {AccountDefaults.AiCapUsdMin} to {max} dollars.");
}

public sealed class UpdateAccountSettingsCommandHandler(
    ITenantContext tenant,
    IAccountRepository accounts,
    IPlaces places,
    IUnitOfWork uow) : IRequestHandler<UpdateAccountSettingsCommand, Result<AccountSettingsDto>>
{
    public async Task<Result<AccountSettingsDto>> Handle(UpdateAccountSettingsCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetAsync(accountId, cancellationToken) is not { } account)
        {
            return CrmErrors.NoAccount;
        }

        // Before anything changes. One that is saved already is not asked about again: a newer list of places may lack it.
        var start = ObservationRules.Normalize(request.StartingPlace);
        if (!string.IsNullOrEmpty(start) && start != account.StartingPlace && ProblemWith(places.FindStart(start).Answer) is { } problem)
        {
            return Error.Validation(new Dictionary<string, string[]> { ["startingPlace"] = [problem] });
        }

        if (request.AccountName is { } name)
        {
            account.Rename(name);
        }

        account.UpdateSettings(
            request.TimeZoneId!.Trim(), request.FollowUpCadenceDays, request.FollowUpMaxAttempts, request.StaleDealDays);
        account.UpdateNewContacts(request.DailyNewContacts ?? account.DailyNewContacts, request.FocusTags ?? account.FocusTags);
        account.ShowNearestNewContactsFirst(request.NewContactsNearestFirst ?? account.NewContactsNearestFirst);
        if (request.StartingPlace is not null)
        {
            account.SetStartingPlace(start);
        }

        if (request.PostalAddress is { } address)
        {
            account.SetPostalAddress(address);
        }

        account.UpdateAi(
            request.AiEnabled ?? account.AiEnabled, request.AiDailyCapUsd ?? account.AiDailyCapUsd, request.AiMonthlyCapUsd ?? account.AiMonthlyCapUsd);
        if (request.AboutMyWork is { } about)
        {
            account.SetAboutMyWork(about);
        }

        if (request.WhatWeDo is { } whatWeDo)
        {
            account.SetWhatWeDo(whatWeDo);
        }

        if (request.Website is { } website)
        {
            account.SetWebsite(website);
        }

        if (request.OptOutSentence is { } optOut)
        {
            account.SetOptOutSentence(optOut);
        }

        if (request.NeverUseWords is { } words)
        {
            account.SetNeverUseWords(words);
        }

        await uow.SaveChangesAsync(cancellationToken);
        return AccountSettingsMapping.ToDto(account);
    }

    private static string? ProblemWith(PlaceAnswer answer) => answer switch
    {
        PlaceAnswer.Found => null,
        PlaceAnswer.Several => "This state has more than one place with that name. Enter the ZIP code instead.",
        PlaceAnswer.Unknown => "We can't find this place. Check the spelling, or enter a ZIP code.",
        _ => "Enter a ZIP code, or a city and state such as Charlotte, NC.",
    };
}

internal static class AccountSettingsMapping
{
    public static AccountSettingsDto ToDto(Account a) =>
        new(a.Name, a.TimeZoneId, a.FollowUpCadenceDays, a.FollowUpMaxAttempts, a.StaleDealDays, AccountSettingLimits.Current,
            a.DailyNewContacts, a.FocusTags, a.PostalAddress, a.AiEnabled, a.AiDailyCapUsd, a.AiMonthlyCapUsd, a.AboutMyWork, a.NeverUseWords,
            a.WhatWeDo, a.Website, a.OptOutSentence, a.StartingPlace, a.NewContactsNearestFirst);
}

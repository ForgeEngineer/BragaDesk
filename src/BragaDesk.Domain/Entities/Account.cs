using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;

namespace BragaDesk.Domain.Entities;

/// <summary>The tenant. Every owned row carries its <see cref="BaseEntity.Id"/> as AccountId.</summary>
public sealed class Account : BaseEntity
{
    public const int NameMaxLength = 200;
    public const int PostalAddressMaxLength = 300;

    /// <summary>Modules a new Account starts with.</summary>
    public const AccountModules DefaultModules = AccountModules.CustomerManagement;

    private Account()
    {
        Name = string.Empty;
        TimeZoneId = AccountDefaults.TimeZoneId;
        FocusTags = [];
        NeverUseWords = [];
        OptOutSentence = AccountDefaults.OptOutSentence;
    }

    public string Name { get; private set; }

    public AccountModules Modules { get; private set; }

    /// <summary>IANA time zone id ("America/New_York"); "today" and task due dates resolve against it.</summary>
    public string TimeZoneId { get; private set; }

    public int FollowUpCadenceDays { get; private set; }

    public int FollowUpMaxAttempts { get; private set; }

    public int StaleDealDays { get; private set; }

    /// <summary>New companies Today suggests per day; 0 is off.</summary>
    public int DailyNewContacts { get; private set; }

    /// <summary>When there are any, only companies with at least one of these tags are suggested.</summary>
    public IReadOnlyList<string> FocusTags { get; private set; }

    /// <summary>"New people to contact" starts with the nearest ones, not with the best to contact.</summary>
    public bool NewContactsNearestFirst { get; private set; }

    /// <summary>Where distances are counted from: a ZIP code, or a city and state. Null: there are no distances.</summary>
    public string? StartingPlace { get; private set; }

    /// <summary>Under every email. May have several lines.</summary>
    public string? PostalAddress { get; private set; }

    /// <summary>One paragraph for {WhatWeDo} in messages.</summary>
    public string? WhatWeDo { get; private set; }

    /// <summary>As it reads in a message ("rivera.example"), for {Website}.</summary>
    public string? Website { get; private set; }

    /// <summary>Under every email, below the postal address. Never empty.</summary>
    public string OptOutSentence { get; private set; }

    public bool AiEnabled { get; private set; }

    public decimal AiDailyCapUsd { get; private set; }

    public decimal AiMonthlyCapUsd { get; private set; }

    /// <summary>What the owner does, in their own words: the only thing AI drafts may say about it.</summary>
    public string? AboutMyWork { get; private set; }

    /// <summary>Words and phrases no AI draft may use, and the app asks about in any other message.</summary>
    public IReadOnlyList<string> NeverUseWords { get; private set; }

    /// <summary>
    /// Only for an account of the public demo: from then on everybody in it is refused, and all of it is deleted. Null, as for
    /// every other account: it never ends, and nothing may delete it.
    /// </summary>
    public DateTime? EndsUtc { get; private set; }

    /// <summary>It was made with the invented customers of the demo.</summary>
    public bool HasSampleData { get; private set; }

    /// <summary>Once, when the account is made: an account that exists can't be given an end.</summary>
    public void MakeDemo(DateTime endsUtc, bool hasSampleData)
    {
        if (EndsUtc is not null || CreatedUtc != default)
        {
            throw new DomainException("Only a new account can be one of the demo.");
        }

        EndsUtc = Guard.Utc(endsUtc, nameof(EndsUtc));
        HasSampleData = hasSampleData;
    }

    public static Account Create(string name, AccountModules modules = DefaultModules) =>
        new()
        {
            Name = Guard.Text(name, nameof(Name), NameMaxLength),
            Modules = modules,
            TimeZoneId = AccountDefaults.TimeZoneId,
            FollowUpCadenceDays = AccountDefaults.FollowUpCadenceDays,
            FollowUpMaxAttempts = AccountDefaults.FollowUpMaxAttempts,
            StaleDealDays = AccountDefaults.StaleDealDays,
            DailyNewContacts = AccountDefaults.DailyNewContacts,
            AiEnabled = AccountDefaults.AiEnabled,
            AiDailyCapUsd = AccountDefaults.AiDailyCapUsd,
            AiMonthlyCapUsd = AccountDefaults.AiMonthlyCapUsd,
        };

    public bool HasModule(AccountModules module) => module != AccountModules.None && Modules.HasFlag(module);

    public void Rename(string name) => Name = Guard.Text(name, nameof(Name), NameMaxLength);

    public void SetModules(AccountModules modules) => Modules = modules;

    /// <summary>Updates the time zone and the follow-up/stale rules. All values are checked before any is applied.</summary>
    public void UpdateSettings(string timeZoneId, int followUpCadenceDays, int followUpMaxAttempts, int staleDealDays)
    {
        var zone = ValidTimeZoneId(timeZoneId);
        var cadence = Guard.Range(
            followUpCadenceDays, nameof(FollowUpCadenceDays),
            AccountDefaults.FollowUpCadenceDaysMin, AccountDefaults.FollowUpCadenceDaysMax);
        var attempts = Guard.Range(
            followUpMaxAttempts, nameof(FollowUpMaxAttempts),
            AccountDefaults.FollowUpMaxAttemptsMin, AccountDefaults.FollowUpMaxAttemptsMax);
        var stale = Guard.Range(
            staleDealDays, nameof(StaleDealDays),
            AccountDefaults.StaleDealDaysMin, AccountDefaults.StaleDealDaysMax);

        TimeZoneId = zone;
        FollowUpCadenceDays = cadence;
        FollowUpMaxAttempts = attempts;
        StaleDealDays = stale;
    }

    /// <summary>Who Today suggests contacting for the first time, and how many a day.</summary>
    public void UpdateNewContacts(int dailyNewContacts, IEnumerable<string?>? focusTags)
    {
        var daily = Guard.Range(
            dailyNewContacts, nameof(DailyNewContacts),
            AccountDefaults.DailyNewContactsMin, AccountDefaults.DailyNewContactsMax);
        FocusTags = TagRules.Normalize(focusTags);
        DailyNewContacts = daily;
    }

    public void ShowNearestNewContactsFirst(bool nearestFirst) => NewContactsNearestFirst = nearestFirst;

    /// <summary>Blank removes it.</summary>
    public void SetStartingPlace(string? text) =>
        StartingPlace = Guard.OptionalText(ObservationRules.Normalize(text), nameof(StartingPlace), AccountDefaults.StartingPlaceMaxLength);

    /// <summary>Blank removes it.</summary>
    public void SetPostalAddress(string? postalAddress) =>
        PostalAddress = Guard.OptionalText(postalAddress?.ReplaceLineEndings("\n"), nameof(PostalAddress), PostalAddressMaxLength);

    /// <summary>One paragraph: line breaks become spaces. Blank removes it.</summary>
    public void SetWhatWeDo(string? text) => WhatWeDo = OneLine(text, nameof(WhatWeDo), AccountDefaults.WhatWeDoMaxLength);

    /// <summary>Blank removes it.</summary>
    public void SetWebsite(string? text) => Website = OneLine(text, nameof(Website), FieldLengths.Url);

    /// <summary>Blank brings the default back: an email always says how to opt out.</summary>
    public void SetOptOutSentence(string? text) =>
        OptOutSentence = OneLine(text, nameof(OptOutSentence), AccountDefaults.OptOutSentenceMaxLength) ?? AccountDefaults.OptOutSentence;

    /// <summary>Whether the AI may be used, and the most it may cost (US dollars, whole cents).</summary>
    public void UpdateAi(bool enabled, decimal dailyCapUsd, decimal monthlyCapUsd)
    {
        var daily = Guard.Money(dailyCapUsd, nameof(AiDailyCapUsd), AccountDefaults.AiCapUsdMin, AccountDefaults.AiDailyCapUsdMax);
        var monthly = Guard.Money(monthlyCapUsd, nameof(AiMonthlyCapUsd), AccountDefaults.AiCapUsdMin, AccountDefaults.AiMonthlyCapUsdMax);
        AiEnabled = enabled;
        AiDailyCapUsd = daily;
        AiMonthlyCapUsd = monthly;
    }

    /// <summary>Blank removes it.</summary>
    public void SetAboutMyWork(string? text) =>
        AboutMyWork = Guard.OptionalText(text?.ReplaceLineEndings("\n"), nameof(AboutMyWork), AccountDefaults.AboutMyWorkMaxLength);

    /// <summary>Trimmed, without blanks or repeats; upper and lower case are the same word.</summary>
    public void SetNeverUseWords(IEnumerable<string?>? words)
    {
        var clean = NormalizeWords(words);
        if (clean.Count > AccountDefaults.NeverUseWordsMaxCount || clean.Any(w => w.Length > AccountDefaults.NeverUseWordMaxLength))
        {
            throw new DomainException($"{nameof(NeverUseWords)} holds at most {AccountDefaults.NeverUseWordsMaxCount} words of {AccountDefaults.NeverUseWordMaxLength} characters.");
        }

        NeverUseWords = clean;
    }

    public static IReadOnlyList<string> NormalizeWords(IEnumerable<string?>? words) =>
        (words ?? []).Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    // These go into messages, where braces are placeholders.
    private static string? OneLine(string? text, string name, int maxLength)
    {
        var line = Guard.OptionalText(ObservationRules.Normalize(text), name, maxLength);
        return line?.IndexOfAny(['{', '}']) >= 0 ? throw new DomainException($"{name} can't have braces.") : line;
    }

    /// <summary>
    /// True for a known IANA id ("America/New_York"); false for Windows ids ("Eastern Standard Time"), blanks and
    /// unknown ids. Validators use it so bad input is a 422, not a domain guard failure.
    /// </summary>
    public static bool IsKnownTimeZoneId(string? timeZoneId) =>
        !string.IsNullOrWhiteSpace(timeZoneId)
        && timeZoneId.Trim().Length <= AccountDefaults.TimeZoneIdMaxLength
        && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId.Trim(), out var zone)
        && zone.HasIanaId;

    /// <summary>Only IANA ids are accepted ("America/New_York"), not Windows ids ("Eastern Standard Time").</summary>
    private static string ValidTimeZoneId(string? timeZoneId)
    {
        var id = Guard.Text(timeZoneId, nameof(TimeZoneId), AccountDefaults.TimeZoneIdMaxLength);
        if (!IsKnownTimeZoneId(id))
        {
            throw new DomainException($"{nameof(TimeZoneId)} '{id}' is not a known IANA time zone.");
        }

        return id;
    }
}

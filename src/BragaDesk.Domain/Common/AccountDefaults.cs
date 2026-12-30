namespace BragaDesk.Domain.Common;

/// <summary>
/// The one place for an Account's setting defaults and allowed ranges (CLAUDE.md §6: one source of truth for numbers).
/// The API will expose these; the UI never hard-codes them.
/// </summary>
public static class AccountDefaults
{
    /// <summary>IANA time zone used to resolve "today" and due dates for the account.</summary>
    public const string TimeZoneId = "America/New_York";

    public const int TimeZoneIdMaxLength = 64;

    /// <summary>Days after the last contact before a follow-up is due.</summary>
    public const int FollowUpCadenceDays = 7;
    public const int FollowUpCadenceDaysMin = 1;
    public const int FollowUpCadenceDaysMax = 90;

    /// <summary>Outbound attempts without a reply before follow-ups stop.</summary>
    public const int FollowUpMaxAttempts = 3;
    public const int FollowUpMaxAttemptsMin = 1;
    public const int FollowUpMaxAttemptsMax = 10;

    /// <summary>Days without activity before an open deal counts as stale.</summary>
    public const int StaleDealDays = 14;
    public const int StaleDealDaysMin = 1;
    public const int StaleDealDaysMax = 180;

    /// <summary>How many companies nobody contacted yet Today suggests each day. 0 turns the suggestions off.</summary>
    public const int DailyNewContacts = 5;
    public const int DailyNewContactsMin = 0;
    public const int DailyNewContactsMax = 25;

    /// <summary>"Skip for now": days until a suggested company may be suggested again.</summary>
    public const int SkipNewContactDays = 30;

    /// <summary>The AI is off until the owner turns it on: customer data goes to an outside service only by choice.</summary>
    public const bool AiEnabled = false;

    /// <summary>US dollars the AI may cost per day and per month (the account's calendar). At the cap it stops.</summary>
    public const decimal AiDailyCapUsd = 1m;
    public const decimal AiMonthlyCapUsd = 10m;
    public const decimal AiCapUsdMin = 0m;
    public const decimal AiDailyCapUsdMax = 50m;
    public const decimal AiMonthlyCapUsdMax = 500m;

    public const int AboutMyWorkMaxLength = 2000;
    public const int StartingPlaceMaxLength = 200;
    public const int WhatWeDoMaxLength = 1000;
    public const int OptOutSentenceMaxLength = 300;

    /// <summary>How someone who gets an email says no.</summary>
    public const string OptOutSentence = "Not interested? Reply \"no thanks\" and I won't write again.";

    public const int NeverUseWordsMaxCount = 50;
    public const int NeverUseWordMaxLength = 50;

    /// <summary>The most emails one user sends in a day (test emails included). Few on purpose: these are letters, not campaigns.</summary>
    public const int DailyEmailLimit = 20;
    public const int DailyEmailLimitMin = 1;
    public const int DailyEmailLimitMax = 50;
}

using BragaDesk.Application.Common;
using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Import;
using BragaDesk.Application.Features.Replies;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Contacts;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using BragaDesk.Domain.Today;
using MediatR;

namespace BragaDesk.Application.Features.AccountSettings;

/// <summary>
/// Every number the help mentions, as it is for this user now: from their settings where it can be changed, else from the rule
/// itself. The help files name them ("{followUpDays}") and never contain the number.
/// </summary>
public sealed record HelpNumbersDto(
    int FollowUpDays,
    int MaxTries,
    int QuietDealDays,
    int NewPeopleADay,
    int EmailsADay,
    int EmailsADayMost,
    decimal AiDayUsd,
    decimal AiMonthUsd,
    int SkipDays,
    int WonDays,
    int ObservationDays,
    int RecentEmailDays,
    int FirstLookDays,
    int CheckMinutes,
    int ImportRows,
    int ImportMegabytes,
    int TagsMost,
    int TeamDays,
    int TeamMost,
    int InviteDays,
    int ResetHours,
    int TeamWorkDays,
    int TeamLatest);

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetHelpNumbersQuery : IRequest<Result<HelpNumbersDto>>;

public sealed class GetHelpNumbersQueryHandler(ITenantContext tenant, IAccountRepository accounts, IEmailStore emails, AccountLimits limits)
    : IRequestHandler<GetHelpNumbersQuery, Result<HelpNumbersDto>>
{
    public async Task<Result<HelpNumbersDto>> Handle(GetHelpNumbersQuery request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || tenant.UserId is not { } userId
            || await accounts.GetAsync(accountId, cancellationToken) is not { } account)
        {
            return CrmErrors.NoAccount;
        }

        var mailbox = await emails.GetMailboxAsync(userId, cancellationToken);
        return new HelpNumbersDto(
            account.FollowUpCadenceDays,
            account.FollowUpMaxAttempts,
            account.StaleDealDays,
            account.DailyNewContacts,
            mailbox?.DailyLimit ?? AccountDefaults.DailyEmailLimit,
            AccountDefaults.DailyEmailLimitMax,
            account.AiDailyCapUsd,
            account.AiMonthlyCapUsd,
            AccountDefaults.SkipNewContactDays,
            TodayEngine.WonWithinDays,
            ObservationRules.OldAfterDays,
            EmailRules.RecentDays,
            MailboxReader.FirstLookDays,
            MailboxReader.CheckEveryMinutes,
            limits.ImportRows,
            ImportLimits.MaxFileMegabytes,
            TagRules.MaxCount,
            ContactQuestion.TeamDays,
            limits.People,
            TeamLimits.InviteDays,
            TeamLimits.ResetHours,
            TeamWork.Days,
            TeamWork.Latest);
    }
}

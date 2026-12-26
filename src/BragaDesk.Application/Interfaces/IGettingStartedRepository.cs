namespace BragaDesk.Application.Interfaces;

/// <summary>What the "Getting started" list looks at, for the current account and this user's own mailbox.</summary>
public interface IGettingStartedRepository
{
    Task<GettingStartedFacts> GetAsync(Guid userId, CancellationToken cancellationToken);
}

/// <param name="TemplateChecked">An email template was saved by a user: a starter template nobody opened does not count.</param>
/// <param name="ContactMade">We reached someone. Notes, imports and emails that came back do not count.</param>
public sealed record GettingStartedFacts(bool MailboxConnected, bool TemplateChecked, bool HasCompany, bool ContactMade);

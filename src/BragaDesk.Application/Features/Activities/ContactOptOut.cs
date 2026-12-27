using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Features.Activities;

/// <summary>
/// "Asked not to be contacted": sets Do Not Contact and closes the open follow-up reminders. Tasks the user wrote stay open.
/// Changes only; the caller saves.
/// </summary>
public sealed class ContactOptOut(ITenantContext tenant, ITaskRepository tasks, IClock clock)
{
    /// <returns>The reminders that were closed.</returns>
    public async Task<IReadOnlyList<TaskItem>> ApplyAsync(Person? person, Company? company, CancellationToken cancellationToken)
    {
        person?.SetDoNotContact(true);
        company?.SetDoNotContact(true);

        var followUps = (await tasks.GetOpenFollowUpsAsync(company?.Id, person?.Id, cancellationToken)).ToList();
        if (company is not null && person is not null && person.CompanyId != company.Id)
        {
            followUps.AddRange(await tasks.GetOpenFollowUpsAsync(null, person.Id, cancellationToken));
        }

        followUps = followUps.Distinct().ToList();
        followUps.ForEach(t => t.Complete(clock.UtcNow, tenant.UserId));
        return followUps;
    }
}

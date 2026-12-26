using BragaDesk.Domain.Capture;

namespace BragaDesk.Application.Interfaces;

/// <summary>The names of everyone in the current account, for finding who a text is about. They are never sent anywhere.</summary>
public interface IContactNames
{
    /// <summary>Every person, with their company's name. Do Not Contact is the effective one: their own or their company's.</summary>
    Task<IReadOnlyList<ContactOption>> PeopleAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ContactOption>> CompaniesAsync(CancellationToken cancellationToken);
}

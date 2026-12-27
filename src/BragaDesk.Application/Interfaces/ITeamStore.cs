using System.Text.Json.Serialization;
using BragaDesk.Domain.Contacts;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Today;

namespace BragaDesk.Application.Interfaces;

/// <summary>A user of the account, as their teammates see them.</summary>
/// <param name="IsActive">False: they were removed from the team, and only their name is left, in the history.</param>
public sealed record TeamMember(Guid Id, string Name, [property: JsonIgnore] bool IsActive = true);

/// <param name="InCharge">Null when it is nobody, or the user themselves.</param>
public sealed record TeammateFacts(InCharge? InCharge, IReadOnlyList<TeamContact> Contacts);

/// <summary>
/// The users who share the current account, and what they did. Users are outside the tenant filter (see <c>AppUser</c>), so
/// every method here is limited to the account of the token; without one there is nobody.
/// </summary>
public interface ITeamStore
{
    /// <summary>Everybody by name: the user, their teammates, and whoever was removed.</summary>
    Task<IReadOnlyList<TeamMember>> GetMembersAsync(CancellationToken cancellationToken);

    /// <summary>Whether it is somebody on the team now: for every user id a client sends.</summary>
    Task<bool> IsMemberAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Who is looking at Today, and what they chose to see. Null when there is nobody in the token.</summary>
    Task<TodayTeam?> GetTodayTeamAsync(CancellationToken cancellationToken);

    /// <summary>"Mine" or "Everybody" on Today, remembered for the user. False when the user no longer exists.</summary>
    Task<bool> ShowEverybodyAsync(bool everybody, CancellationToken cancellationToken);

    /// <summary>
    /// After a real contact of ours: whoever did it is in charge from now on, if nobody was. One statement, so two people at the
    /// same time can't both be. Saved at once: call it in the transaction the activity is saved in.
    /// </summary>
    Task TakeChargeAsync(Activity activity, CancellationToken cancellationToken);

    /// <summary>
    /// Whether a teammate is in charge of this company (or person without one), and how teammates reached it, anyone there, or
    /// this address since then. Emails still on their way count. Always read from the database. Nothing with one user.
    /// </summary>
    Task<TeammateFacts> GetTeammateFactsAsync(Guid? companyId, Guid? personId, string? address, DateTime sinceUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Until the transaction ends, nobody else in this account gets past this point: what is asked and saved after it is one step.
    /// </summary>
    Task WaitForTurnAsync(CancellationToken cancellationToken);
}

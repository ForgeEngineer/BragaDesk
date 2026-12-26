using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Capture;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>One table at a time, put together in memory: no join for PostgreSQL to get wrong (CLAUDE.md §1.19).</summary>
public sealed class ContactNames(AppDbContext db) : IContactNames
{
    private IReadOnlyList<ContactOption>? _companies;

    public async Task<IReadOnlyList<ContactOption>> CompaniesAsync(CancellationToken cancellationToken) =>
        _companies ??= await db.Companies.AsNoTracking()
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new ContactOption(null, c.Id, null, c.Name, c.DoNotContact))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ContactOption>> PeopleAsync(CancellationToken cancellationToken)
    {
        var companies = (await CompaniesAsync(cancellationToken)).ToDictionary(c => c.CompanyId!.Value);
        var people = await db.People.AsNoTracking()
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Name, p.CompanyId, p.DoNotContact })
            .ToListAsync(cancellationToken);
        return people.ConvertAll(p =>
        {
            var company = p.CompanyId is { } id ? companies.GetValueOrDefault(id) : null;
            return new ContactOption(p.Id, company?.CompanyId, p.Name, company?.CompanyName, p.DoNotContact || company?.DoNotContact == true);
        });
    }
}

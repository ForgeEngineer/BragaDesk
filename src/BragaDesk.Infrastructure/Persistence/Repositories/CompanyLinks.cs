using BragaDesk.Application.Features.Companies;
using BragaDesk.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// The current people (with who is the main contact) and the deals of the companies on one page, read with one query, so that what is linked to them can
/// then be looked up by id in one table at a time. Joining those tables in SQL instead took PostgreSQL 400 ms and more per page
/// on tables without statistics: it expects one row per account and reads the whole account again for every row.
/// </summary>
internal sealed class CompanyLinks
{
    private readonly HashSet<Guid> _companies;
    private readonly Dictionary<Guid, Guid> _companyOfPerson = [];
    private readonly Dictionary<Guid, Guid> _companyOfDeal = [];

    private CompanyLinks(IReadOnlyList<Guid> companyIds) => (CompanyIds, _companies) = (companyIds, [.. companyIds]);

    private enum Kind
    {
        Person = 1,
        OpenDeal = 2,
        ClosedDeal = 3,
    }

    public IReadOnlyList<Guid> CompanyIds { get; }

    public IReadOnlyList<Guid> PersonIds => [.. _companyOfPerson.Keys];

    public IReadOnlyList<Guid> DealIds => [.. _companyOfDeal.Keys];

    public HashSet<Guid> WithOpenDeal { get; } = [];

    public Dictionary<Guid, PrimaryContactDto> PrimaryContacts { get; } = [];

    public static async Task<CompanyLinks> LoadAsync(AppDbContext db, IReadOnlyList<Guid> companyIds, CancellationToken ct)
    {
        var links = new CompanyLinks(companyIds);
        var rows = await db.People
            .Where(p => p.CompanyId != null && companyIds.Contains(p.CompanyId.Value))
            .Select(p => new Row
            {
                CompanyId = p.CompanyId!.Value,
                Id = p.Id,
                Kind = Kind.Person,
                IsPrimaryContact = p.IsPrimaryContact,
                Name = p.Name,
                Title = p.Title,
                Email = p.Email,
                Phone = p.Phone,
                LinkedInUrl = p.LinkedInUrl,
                DoNotContact = p.DoNotContact,
                EmailFails = p.EmailFailedUtc != null,
            })
            .Concat(db.Deals
                .Where(d => d.CompanyId != null && companyIds.Contains(d.CompanyId.Value))
                .Select(d => new Row
                {
                    CompanyId = d.CompanyId!.Value,
                    Id = d.Id,
                    Kind = d.Stage != DealStage.Won && d.Stage != DealStage.Lost ? Kind.OpenDeal : Kind.ClosedDeal,
                    IsPrimaryContact = false,
                    Name = d.Title,
                    Title = null,
                    Email = null,
                    Phone = null,
                    LinkedInUrl = null,
                    DoNotContact = false,
                    EmailFails = false,
                }))
            .ToListAsync(ct);

        foreach (var row in rows)
        {
            (row.Kind == Kind.Person ? links._companyOfPerson : links._companyOfDeal).Add(row.Id, row.CompanyId);
            if (row.Kind == Kind.OpenDeal)
            {
                links.WithOpenDeal.Add(row.CompanyId);
            }

            if (row.IsPrimaryContact)
            {
                links.PrimaryContacts.Add(
                    row.CompanyId, new PrimaryContactDto(row.Id, row.Name, row.Title, row.Email, row.Phone, row.LinkedInUrl, row.DoNotContact, row.EmailFails));
            }
        }

        return links;
    }

    /// <summary>Which companies of the page something with these links belongs to: directly, through a person, through a deal.</summary>
    public IEnumerable<Guid> OwnersOf(Guid? companyId, Guid? personId, Guid? dealId)
    {
        var owners = new HashSet<Guid>();
        if (companyId is { } company && _companies.Contains(company))
        {
            owners.Add(company);
        }

        if (personId is { } person && _companyOfPerson.TryGetValue(person, out var ofPerson))
        {
            owners.Add(ofPerson);
        }

        if (dealId is { } deal && _companyOfDeal.TryGetValue(deal, out var ofDeal))
        {
            owners.Add(ofDeal);
        }

        return owners;
    }

    private sealed class Row
    {
        public Guid CompanyId { get; init; }

        public Guid Id { get; init; }

        public Kind Kind { get; init; }

        public bool IsPrimaryContact { get; init; }

        public required string Name { get; init; }

        public string? Title { get; init; }

        public string? Email { get; init; }

        public string? Phone { get; init; }

        public string? LinkedInUrl { get; init; }

        public bool DoNotContact { get; init; }

        public bool EmailFails { get; init; }
    }
}

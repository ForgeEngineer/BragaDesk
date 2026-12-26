using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// The names behind the links of the rows on one page, read by id with one query after the page itself. As a lookup per row
/// inside the page's query, PostgreSQL also made it for every row skipped to reach the page, reading the whole account each time
/// when it had no statistics: 3 seconds for page 50 of the activity. Names come through the filtered sets, so a deleted
/// record shows none.
/// </summary>
internal sealed class RecordNames
{
    private readonly Dictionary<Guid, string> _names;

    private RecordNames(Dictionary<Guid, string> names) => _names = names;

    public static async Task<RecordNames> LoadAsync(
        AppDbContext db, IEnumerable<Guid?> companyIds, IEnumerable<Guid?> personIds, IEnumerable<Guid?> dealIds, CancellationToken ct)
    {
        var (companies, people, deals) = (Ids(companyIds), Ids(personIds), Ids(dealIds));
        if (companies.Count + people.Count + deals.Count == 0)
        {
            return new RecordNames([]);
        }

        // An id is never in two of these tables.
        return new RecordNames(await db.Companies.Where(c => companies.Contains(c.Id)).Select(c => new { c.Id, c.Name })
            .Concat(db.People.Where(p => people.Contains(p.Id)).Select(p => new { p.Id, p.Name }))
            .Concat(db.Deals.Where(d => deals.Contains(d.Id)).Select(d => new { d.Id, Name = d.Title }))
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct));
    }

    public string? Of(Guid? id) => id is { } value ? _names.GetValueOrDefault(value) : null;

    private static List<Guid> Ids(IEnumerable<Guid?> ids) => ids.OfType<Guid>().Distinct().ToList();
}

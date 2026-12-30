using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Places;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// How far companies are from where the account starts. Never stored: worked out when a list is read, so another starting
/// place, city or ZIP code counts at once, and companies from before this existed have their distance too.
/// </summary>
internal static class Distances
{
    /// <summary>Null when the account has no starting place, or it is no longer found.</summary>
    public static async Task<GeoPoint?> StartAsync(AppDbContext db, ITenantContext tenant, IPlaces places, CancellationToken ct)
    {
        // Accounts has no tenant filter (it IS the tenant), so the id comes from the token here.
        if (tenant.AccountId is not { } accountId)
        {
            return null;
        }

        var text = await db.Accounts.Where(a => a.Id == accountId).Select(a => a.StartingPlace).FirstOrDefaultAsync(ct);
        return text is null ? null : places.FindStart(text).Position;
    }

    /// <summary>In whole miles, as it is shown.</summary>
    public static int? Shown(GeoPoint? start, GeoPoint? place) =>
        start is { } from && place is { } to ? (int)Math.Round(from.MilesTo(to), MidpointRounding.AwayFromZero) : null;

    /// <summary>Where every company of the account is; null for one that isn't found.</summary>
    public static async Task<Dictionary<Guid, GeoPoint?>> OfCompaniesAsync(AppDbContext db, IPlaces places, CancellationToken ct) =>
        (await db.Companies.AsNoTracking().Select(c => new { c.Id, c.ZipCode, c.City, c.State }).ToListAsync(ct))
            .ToDictionary(c => c.Id, c => places.Find(c.ZipCode, c.City, c.State));
}

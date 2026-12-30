using System.Linq.Expressions;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Features.Companies;

/// <summary>Hand-written mapping (no AutoMapper). Primary contact and next step are added by the repository.</summary>
public static class CompanyMappings
{
    /// <summary>Server-side projection, so list queries select only the columns the DTO needs.</summary>
    public static readonly Expression<Func<Company, CompanyDto>> Projection =
        c => new CompanyDto(
            c.Id, c.Name, c.Website, c.Phone, c.Email, c.Industry, c.City, c.State,
            c.Status, c.Source, c.DoNotContact, c.Tags, c.CreatedUtc, c.UpdatedUtc)
        {
            ZipCode = c.ZipCode,
            EmailFails = c.EmailFailedUtc != null,
            InChargeUserId = c.InChargeUserId,
        };
}

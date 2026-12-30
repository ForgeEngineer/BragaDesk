using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Features.People;

/// <summary>
/// Builds a <see cref="PersonDto"/> with the domain helpers (<see cref="Person.EffectiveStatus"/>,
/// <see cref="Person.IsEffectivelyDoNotContact"/>). The list query computes the same values in SQL
/// (PersonRepository); an integration test checks that the two agree.
/// </summary>
public static class PersonMappings
{
    public static PersonDto ToDto(this Person p, Company? company)
    {
        var own = p.CompanyId is not null && company?.Id == p.CompanyId ? company : null;

        // A linked company that cannot be read (data damage) falls back to the person's own values
        // instead of failing the domain helpers' own-company guard.
        var usable = p.CompanyId is null || own is not null;
        return new PersonDto(
            p.Id, p.Name, p.Title, p.Email, p.Phone, p.LinkedInUrl,
            p.CompanyId,
            own?.Name,
            p.IsPrimaryContact,
            p.Status,
            usable ? p.EffectiveStatus(own) : p.Status,
            p.Source,
            p.DoNotContact,
            usable ? p.IsEffectivelyDoNotContact(own) : p.DoNotContact,
            p.Tags,
            p.CreatedUtc,
            p.UpdatedUtc)
        {
            EmailFails = p.EmailFailedUtc is not null,
            InChargeUserId = usable ? p.EffectiveInCharge(own) : p.InChargeUserId,
        };
    }

    /// <summary>Loads the person's company (if any) and next step, and maps.</summary>
    public static async Task<PersonDto> ToDtoAsync(
        this Person p,
        IPersonRepository people,
        ICompanyRepository companies,
        CancellationToken ct)
    {
        var company = p.CompanyId is { } companyId ? await companies.GetAsync(companyId, ct) : null;
        var step = await people.GetNextStepAsync(p.Id, ct);
        return p.ToDto(company) with
        {
            NextStep = step,
            DistanceMiles = company is null ? null : await companies.GetDistanceAsync(company, ct),
            NeedsNextStep = step is null && await people.HasContactOrOpenDealAsync(p.Id, ct),
        };
    }
}

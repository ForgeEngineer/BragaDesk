using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Tags;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.People.Queries.GetPersonTags;

/// <summary>
/// Every tag on the people who match the same search and filters as the list, with its count, most used first. Not
/// paged: it fills one filter list.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetPersonTagsQuery(string? Search = null, PersonListFilter? Filter = null)
    : IRequest<Result<IReadOnlyList<TagCount>>>, IPersonFilterQuery;

public sealed class GetPersonTagsQueryValidator : AbstractValidator<GetPersonTagsQuery>
{
    public GetPersonTagsQueryValidator()
    {
        RuleFor(q => q.Search).MaximumLength(PaginationRequest.MaxSearchLength);
        this.AddFilterRules();
    }
}

public sealed class GetPersonTagsQueryHandler(IPersonRepository people)
    : IRequestHandler<GetPersonTagsQuery, Result<IReadOnlyList<TagCount>>>
{
    public async Task<Result<IReadOnlyList<TagCount>>> Handle(GetPersonTagsQuery request, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<TagCount>>.Success(await people.GetTagCountsAsync(request.Filter ?? new PersonListFilter(), request.Search, cancellationToken));
}

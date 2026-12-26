using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using MediatR;

namespace BragaDesk.Application.Features.Auth.Queries.GetRegistration;

/// <summary>Whether self-registration is open. Anonymous: it says nothing about any user or account.</summary>
public sealed record GetRegistrationQuery : IRequest<Result<RegistrationDto>>;

public sealed class GetRegistrationQueryHandler(IRegistrationPolicy policy)
    : IRequestHandler<GetRegistrationQuery, Result<RegistrationDto>>
{
    public Task<Result<RegistrationDto>> Handle(GetRegistrationQuery request, CancellationToken cancellationToken) =>
        Task.FromResult<Result<RegistrationDto>>(new RegistrationDto(policy.IsRegistrationAllowed, policy.PasswordMinLength));
}

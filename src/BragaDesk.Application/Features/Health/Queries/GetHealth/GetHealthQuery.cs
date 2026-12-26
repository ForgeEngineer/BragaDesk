using BragaDesk.Application.Common.Results;
using MediatR;

namespace BragaDesk.Application.Features.Health.Queries.GetHealth;

/// <summary>Anonymous liveness check: can we reach the database? No side effects.</summary>
public sealed record GetHealthQuery : IRequest<Result<HealthDto>>;

public sealed class GetHealthQueryHandler(Interfaces.IDatabaseHealthCheck database)
    : IRequestHandler<GetHealthQuery, Result<HealthDto>>
{
    public async Task<Result<HealthDto>> Handle(GetHealthQuery request, CancellationToken cancellationToken) =>
        await database.CanConnectAsync(cancellationToken)
            ? new HealthDto("healthy", "up")
            : new HealthDto("unhealthy", "down");
}

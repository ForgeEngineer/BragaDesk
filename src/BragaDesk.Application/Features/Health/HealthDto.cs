namespace BragaDesk.Application.Features.Health;

public sealed record HealthDto(string Status, string Database)
{
    public bool IsHealthy => Status == "healthy";
}

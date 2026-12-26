using System.Reflection;
using BragaDesk.Application;
using BragaDesk.Domain.Common;
using BragaDesk.Infrastructure.Persistence;

namespace BragaDesk.ArchitectureTests;

internal static class Layers
{
    public const string DomainNs = "BragaDesk.Domain";
    public const string ApplicationNs = "BragaDesk.Application";
    public const string InfrastructureNs = "BragaDesk.Infrastructure";
    public const string ApiNs = "BragaDesk.API";

    public const string MediatR = "MediatR";
    public const string EfCore = "Microsoft.EntityFrameworkCore";
    public const string AspNetCore = "Microsoft.AspNetCore";

    /// <summary>
    /// Third-party SDKs that may only be referenced by Infrastructure (§4).
    /// Add every new external SDK here when it is introduced.
    /// </summary>
    public static readonly string[] ExternalSdks =
    [
        "Npgsql",
        "Anthropic",
        "OpenAI",
        "MailKit",
        "MimeKit",
        "SendGrid",
        "Azure",
        "Amazon",
        "Google.Apis",
        "ExcelDataReader",
    ];

    public static readonly Assembly Domain = typeof(BaseEntity).Assembly;
    public static readonly Assembly Application = ApplicationAssembly.Reference;
    public static readonly Assembly Infrastructure = typeof(AppDbContext).Assembly;
    public static readonly Assembly Api = typeof(Program).Assembly;
}

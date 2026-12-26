using Mono.Cecil;
using NetArchTest.Rules;

namespace BragaDesk.ArchitectureTests;

/// <summary>
/// Matches API types that are NOT the composition root. Program.cs and Middleware/ConfigurationMiddleware.cs
/// (and compiler-generated types nested in them) may reference Infrastructure and EF Core for DI registration.
/// </summary>
internal sealed class NotCompositionRootRule : ICustomRule
{
    private static readonly HashSet<string> CompositionRoot =
    [
        "Program",
        "BragaDesk.API.Middleware.ConfigurationMiddleware",
    ];

    public bool MeetsRule(TypeDefinition type)
    {
        var outermost = type;
        while (outermost.DeclaringType is not null)
        {
            outermost = outermost.DeclaringType;
        }

        return !CompositionRoot.Contains(outermost.FullName);
    }
}

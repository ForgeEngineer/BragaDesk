using System.Reflection;
using BragaDesk.Application.Common.Messaging;
using BragaDesk.Domain.Enums;
using MediatR;

namespace BragaDesk.ArchitectureTests;

/// <summary>Every request of the customer-management features is behind the CustomerManagement module guard (§1.2).</summary>
public sealed class ModuleGuardConventionTests
{
    private static readonly string[] CustomerManagementFeatures =
    [
        "Companies", "People", "Deals", "Activities", "Tasks", "AccountSettings", "Import", "Today", "Templates", "Ai", "Capture", "Email", "Messages", "Team",
    ];

    [Fact]
    public void Customer_management_requests_require_the_module()
    {
        var requests = CustomerManagementRequests().ToList();
        Assert.True(requests.Count > 30, $"Expected the batch-4 requests to be found, found {requests.Count}.");

        var offenders = requests
            .Where(t => t.GetCustomAttribute<RequiresModuleAttribute>()?.Module != AccountModules.CustomerManagement)
            .Select(t => t.FullName)
            .ToList();

        Assert.True(offenders.Count == 0, "Missing [RequiresModule(CustomerManagement)]:\n  " + string.Join("\n  ", offenders));
    }

    private static IEnumerable<Type> CustomerManagementRequests() =>
        Layers.Application.GetTypes().Where(t =>
            t is { IsClass: true, IsAbstract: false }
            && CustomerManagementFeatures.Any(f => t.Namespace?.StartsWith($"BragaDesk.Application.Features.{f}", StringComparison.Ordinal) == true)
            && t.GetInterfaces().Any(i => i == typeof(IBaseRequest)));
}

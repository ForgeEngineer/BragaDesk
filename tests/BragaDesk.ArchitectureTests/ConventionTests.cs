using System.Reflection;
using BragaDesk.Application.Common.Messaging;
using MediatR;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NetArchTest.Rules;

namespace BragaDesk.ArchitectureTests;

/// <summary>CLAUDE.md §4/§5 conventions.</summary>
public sealed class ConventionTests
{
    [Fact]
    public void Every_command_declares_whether_it_mutates()
    {
        var result = Types.InAssembly(Layers.Application)
            .That().AreClasses()
            .And().HaveNameEndingWith("Command")
            .Should().ImplementInterface(typeof(IMutatingCommand))
            .Or().ImplementInterface(typeof(IAllowedWhenReadOnly))
            .GetResult();

        ArchitectureAssert.Passes(result, "Every *Command must implement IMutatingCommand or IAllowedWhenReadOnly.");
    }

    [Fact]
    public void Controllers_inject_only_IMediator()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var constructors = Controllers().SelectMany(c => c.GetConstructors(all)
            .Where(ctor => !ctor.GetParameters().Select(p => p.ParameterType).SequenceEqual([typeof(IMediator)]))
            .Select(ctor => $"{c.FullName}({string.Join(", ", ctor.GetParameters().Select(p => p.ParameterType.Name))})"));

        // The ways around the constructor: a service as an action parameter or a property.
        var actions = Controllers().SelectMany(c => c.GetMethods(all)
            .Where(m => m.GetParameters().Any(p => IsFromServices(p.GetCustomAttributes(true))))
            .Select(m => $"{c.FullName}.{m.Name} takes a service"));
        var properties = Controllers().SelectMany(c => c.GetProperties(all)
            .Where(p => IsFromServices(p.GetCustomAttributes(true)))
            .Select(p => $"{c.FullName}.{p.Name} is a service"));

        var offenders = constructors.Concat(actions).Concat(properties).ToList();
        Assert.True(
            offenders.Count == 0,
            $"Controllers inject IMediator and nothing else:{Environment.NewLine}  " + string.Join(Environment.NewLine + "  ", offenders));
    }

    private static bool IsFromServices(object[] attributes) =>
        attributes.Any(a => a is IFromServiceMetadata or FromKeyedServicesAttribute);

    [Fact]
    public void Controllers_are_found_by_the_convention_tests()
    {
        // Guards the test above against silently checking nothing.
        Assert.Contains(Controllers(), c => c.Name == "CompaniesController");
    }

    private static IEnumerable<Type> Controllers() =>
        Layers.Api.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ControllerBase).IsAssignableFrom(t));
}

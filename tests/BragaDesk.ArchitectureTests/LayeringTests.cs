using NetArchTest.Rules;

namespace BragaDesk.ArchitectureTests;

/// <summary>CLAUDE.md §4: dependencies point inward.</summary>
public sealed class LayeringTests
{
    [Fact]
    public void Domain_depends_on_nothing_else_in_the_solution()
    {
        var result = Types.InAssembly(Layers.Domain)
            .ShouldNot()
            .HaveDependencyOnAny(Layers.ApplicationNs, Layers.InfrastructureNs, Layers.ApiNs)
            .GetResult();

        ArchitectureAssert.Passes(result, "Domain must not depend on Application, Infrastructure or API.");
    }

    [Fact]
    public void Domain_does_not_depend_on_frameworks()
    {
        var result = Types.InAssembly(Layers.Domain)
            .ShouldNot()
            .HaveDependencyOnAny(Layers.MediatR, Layers.EfCore, Layers.AspNetCore)
            .GetResult();

        ArchitectureAssert.Passes(result, "Domain must not depend on MediatR, EF Core or ASP.NET Core.");
    }

    [Fact]
    public void Application_does_not_depend_on_Infrastructure_or_API()
    {
        var result = Types.InAssembly(Layers.Application)
            .ShouldNot()
            .HaveDependencyOnAny(Layers.InfrastructureNs, Layers.ApiNs)
            .GetResult();

        ArchitectureAssert.Passes(result, "Application must not depend on Infrastructure or API.");
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_API()
    {
        var result = Types.InAssembly(Layers.Infrastructure)
            .ShouldNot()
            .HaveDependencyOn(Layers.ApiNs)
            .GetResult();

        ArchitectureAssert.Passes(result, "Infrastructure must not depend on API.");
    }

    [Fact]
    public void API_outside_the_composition_root_does_not_use_EF_Core_or_Infrastructure()
    {
        var result = Types.InAssembly(Layers.Api)
            .That()
            .MeetCustomRule(new NotCompositionRootRule())
            .ShouldNot()
            .HaveDependencyOnAny(Layers.EfCore, Layers.InfrastructureNs)
            .GetResult();

        ArchitectureAssert.Passes(
            result,
            "Only Program.cs and ConfigurationMiddleware may reference EF Core (DbContext) or Infrastructure.");
    }

    [Fact]
    public void External_SDKs_are_referenced_only_by_Infrastructure()
    {
        var domain = Types.InAssembly(Layers.Domain)
            .ShouldNot().HaveDependencyOnAny(Layers.ExternalSdks).GetResult();
        var application = Types.InAssembly(Layers.Application)
            .ShouldNot().HaveDependencyOnAny(Layers.ExternalSdks).GetResult();
        var api = Types.InAssembly(Layers.Api)
            .That().MeetCustomRule(new NotCompositionRootRule())
            .ShouldNot().HaveDependencyOnAny(Layers.ExternalSdks).GetResult();

        ArchitectureAssert.Passes(domain, "Domain must not reference an external SDK.");
        ArchitectureAssert.Passes(application, "Application must not reference an external SDK.");
        ArchitectureAssert.Passes(api, "API must not reference an external SDK (outside the composition root).");
    }

    [Theory]
    [InlineData("ExcelDataReader")]
    [InlineData("Anthropic")]
    [InlineData("MailKit")]
    [InlineData("MimeKit.Core")]
    public void Libraries_of_Infrastructure_are_used_only_there(string library)
    {
        foreach (var assembly in new[] { Layers.Domain, Layers.Application, Layers.Api })
        {
            // No exception for the composition root: it registers our reader, never the library.
            var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOn(library).GetResult();
            ArchitectureAssert.Passes(result, $"{assembly.GetName().Name} must not use {library}.");
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), a => a.Name == library);
        }

        // Guards the checks above against a renamed library: Infrastructure really does use it.
        Assert.Contains(Layers.Infrastructure.GetReferencedAssemblies(), a => a.Name == library);
    }
}

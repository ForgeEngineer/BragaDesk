using NetArchTest.Rules;

namespace BragaDesk.ArchitectureTests;

internal static class ArchitectureAssert
{
    public static void Passes(TestResult result, string rule)
    {
        var offenders = result.FailingTypeNames ?? [];
        Assert.True(
            result.IsSuccessful,
            $"Architecture rule broken: {rule}{Environment.NewLine}Offending types:{Environment.NewLine}  " +
            string.Join(Environment.NewLine + "  ", offenders));
    }
}

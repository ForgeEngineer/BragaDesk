using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("BragaDesk.IntegrationTests.Postgres.PostgresTestFramework", "BragaDesk.IntegrationTests")]

namespace BragaDesk.IntegrationTests.Postgres;

/// <summary>
/// xUnit's own framework plus one end-of-run step: dropping the run's PostgreSQL database (<see cref="TestDatabase"/>).
/// xUnit v2 has no assembly fixture, so the assembly runner drops it after the last test and before it reports the
/// run finished (a failure to drop is reported as an error of the run). <see cref="TestDatabase"/> also drops on
/// process exit, and every run drops leftovers older than 24 hours.
/// </summary>
public sealed class PostgresTestFramework(IMessageSink messageSink) : XunitTestFramework(messageSink)
{
    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assemblyName) =>
        new Executor(assemblyName, SourceInformationProvider, DiagnosticMessageSink);

    private sealed class Executor(AssemblyName assemblyName, ISourceInformationProvider sourceInformationProvider, IMessageSink diagnosticMessageSink)
        : XunitTestFrameworkExecutor(assemblyName, sourceInformationProvider, diagnosticMessageSink)
    {
        protected override async void RunTestCases(
            IEnumerable<IXunitTestCase> testCases,
            IMessageSink executionMessageSink,
            ITestFrameworkExecutionOptions executionOptions)
        {
            using var runner = new Runner(TestAssembly, testCases, DiagnosticMessageSink, executionMessageSink, executionOptions);
            await runner.RunAsync();
        }
    }

    private sealed class Runner(
        ITestAssembly testAssembly,
        IEnumerable<IXunitTestCase> testCases,
        IMessageSink diagnosticMessageSink,
        IMessageSink executionMessageSink,
        ITestFrameworkExecutionOptions executionOptions)
        : XunitTestAssemblyRunner(testAssembly, testCases, diagnosticMessageSink, executionMessageSink, executionOptions)
    {
        protected override async Task BeforeTestAssemblyFinishedAsync()
        {
            Aggregator.Run(TestDatabase.Drop);
            await base.BeforeTestAssemblyFinishedAsync();
        }
    }
}

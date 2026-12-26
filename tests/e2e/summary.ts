import type { FullConfig, FullResult, Reporter, Suite, TestCase, TestResult } from '@playwright/test/reporter';

/** Says only what failed, and one line at the end. Everything else is in the HTML report. */
export default class Summary implements Reporter {
  private root!: Suite;
  private readonly started = Date.now();

  printsToStdio = (): boolean => true;

  onBegin(_: FullConfig, suite: Suite): void {
    this.root = suite;
  }

  onTestEnd(test: TestCase, result: TestResult): void {
    if (test.expectedStatus === result.status || result.status === 'skipped') return;
    console.log(`\nFAILED ${test.titlePath().filter(Boolean).join(' > ')}`);
    for (const e of result.errors) console.log((e.snippet ? `${e.message}\n${e.snippet}` : e.message ?? e.value ?? '').trim());
  }

  onError(error: { message?: string }): void {
    console.log(error.message);
  }

  onEnd(result: FullResult): void {
    const count = { expected: 0, unexpected: 0, flaky: 0, skipped: 0 };
    for (const test of this.root?.allTests() ?? []) count[test.outcome()]++;
    const pictures = process.env['BD_E2E_SCREENSHOTS'] ? ' (including the ones that only take pictures)' : '';
    console.log(
      `\nE2E ${result.status}: ${count.expected} passed${pictures}, ${count.unexpected} failed, ${count.skipped} skipped, ` +
      `in ${Math.round((Date.now() - this.started) / 1000)} s. Report: tests/e2e/report/index.html`,
    );
  }
}

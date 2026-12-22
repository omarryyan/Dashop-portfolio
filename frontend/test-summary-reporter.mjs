// Vitest custom reporter: prints one clear passed/failed summary line after
// the tree reporter, so the failed count is always visible (the built-in
// reporter only shows it when it is greater than zero).
// Registered in angular.json via:
//   "reporters": ["tree", "./test-summary-reporter.mjs"]
export default class TestSummaryReporter {
  onTestRunEnd(testModules, unhandledErrors = []) {
    let passed = 0;
    let failed = 0;
    let skipped = 0;
    let todo = 0;
    let total = 0;

    for (const testModule of testModules ?? []) {
      const tests = testModule?.children?.allTests?.() ?? [];
      for (const testCase of tests) {
        total += 1;
        const state = testCase.result()?.state;
        if (state === 'passed') passed += 1;
        else if (state === 'failed') failed += 1;
        else if (state === 'skipped') skipped += 1;
        else if (state === 'todo') todo += 1;
      }
    }

    const hasErrors = failed > 0 || (unhandledErrors?.length ?? 0) > 0;
    const icon = hasErrors ? '❌' : '✅';
    // eslint-disable-next-line no-console
    console.log(
      `\n${icon} Result: ${passed} passed · ${failed} failed · ${skipped} skipped · ${todo} todo (${total} total)`,
    );
    if (failed > 0) {
      // eslint-disable-next-line no-console
      console.log('   Look for the ✗ tests in the tree above for details.');
    }
  }
}

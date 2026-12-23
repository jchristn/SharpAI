namespace Test.Nunit
{
    using System;
    using System.Collections;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;

    using NUnit.Framework;

    using Test.Shared;

    using Touchstone.Core;
    using Touchstone.NunitAdapter;

    /// <summary>
    /// Exposes each SharpAI Touchstone descriptor as an individual NUnit test case.
    /// </summary>
    [TestFixture]
    public sealed class SharpAINunitTests
    {
        private static IEnumerable TestCases()
        {
            return new TouchstoneTestCaseSource(SharpAISuites.All);
        }

        /// <summary>
        /// Execute a single descriptor.
        /// </summary>
        /// <param name="testCase">Test case to execute.</param>
        /// <returns>Task.</returns>
        [Test]
        [TestCaseSource(nameof(TestCases))]
        public async Task RunCase(TestCaseDescriptor testCase)
        {
            // Suites share state through BeforeSuite/AfterSuite hooks (for example the live model fixture), so run them
            // around each case exactly as the xUnit adapter does.
            TestSuiteDescriptor? suite = SharpAISuites.All.FirstOrDefault(candidate => String.Equals(candidate.SuiteId, testCase.SuiteId, StringComparison.Ordinal));
            try
            {
                if (suite?.BeforeSuiteAsync != null) await suite.BeforeSuiteAsync(CancellationToken.None).ConfigureAwait(false);
                await testCase.ExecuteAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                if (suite?.AfterSuiteAsync != null) await suite.AfterSuiteAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}

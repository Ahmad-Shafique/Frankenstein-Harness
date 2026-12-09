using Xunit;

public sealed class M4ReadingScenarioTests
{
    public static IEnumerable<object[]> Cases => ContractAssertionCatalog.Rows("m4-reading");

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task M4ReadingAssertion(int index, string name)
    {
        var actual = await ContractSuiteRunCache.GetAsync("m4-reading", check =>
        {
            M4ReadingContracts.Run(null, M4TestSupport.RepositoryRoot, check);
            return Task.CompletedTask;
        });
        ContractAssertionChecks.AssertCase(actual, index, name);
    }

    [Fact]
    public async Task AssertionCatalogMatchesExecutedScenario()
    {
        var expected = ContractAssertionCatalog.Load("m4-reading");
        var actual = await ContractSuiteRunCache.GetAsync("m4-reading", check =>
        {
            M4ReadingContracts.Run(null, M4TestSupport.RepositoryRoot, check);
            return Task.CompletedTask;
        });
        ContractAssertionChecks.AssertInventory(actual, expected);
    }
}

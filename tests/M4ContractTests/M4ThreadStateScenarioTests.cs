using Xunit;

public sealed class M4ThreadStateScenarioTests
{
    public static IEnumerable<object[]> Cases => ContractAssertionCatalog.Rows("m4-threads");

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task M4ThreadAssertion(int index, string name)
    {
        var actual = await ContractSuiteRunCache.GetAsync("m4-threads", check =>
        {
            M4ThreadStateContracts.Run(null, M4TestSupport.RepositoryRoot, check);
            return Task.CompletedTask;
        });
        ContractAssertionChecks.AssertCase(actual, index, name);
    }

    [Fact]
    public async Task AssertionCatalogMatchesExecutedScenario()
    {
        var expected = ContractAssertionCatalog.Load("m4-threads");
        var actual = await ContractSuiteRunCache.GetAsync("m4-threads", check =>
        {
            M4ThreadStateContracts.Run(null, M4TestSupport.RepositoryRoot, check);
            return Task.CompletedTask;
        });
        ContractAssertionChecks.AssertInventory(actual, expected);
    }
}

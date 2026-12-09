using Xunit;

public sealed class M4ContractsScenarioTests
{
    public static IEnumerable<object[]> Cases => ContractAssertionCatalog.Rows("m4-contracts");

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task M4ContractAssertion(int index, string name)
    {
        var actual = await ContractSuiteRunCache.GetAsync("m4-contracts", check =>
        {
            M4ContractsCheck.Run(M4TestSupport.RepositoryRoot, check);
            return Task.CompletedTask;
        });
        ContractAssertionChecks.AssertCase(actual, index, name);
    }

    [Fact]
    public async Task AssertionCatalogMatchesExecutedScenario()
    {
        var expected = ContractAssertionCatalog.Load("m4-contracts");
        var actual = await ContractSuiteRunCache.GetAsync("m4-contracts", check =>
        {
            M4ContractsCheck.Run(M4TestSupport.RepositoryRoot, check);
            return Task.CompletedTask;
        });
        ContractAssertionChecks.AssertInventory(actual, expected);
    }
}

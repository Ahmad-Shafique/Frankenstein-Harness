using Xunit;

public sealed class DefaultContractAssertionTests
{
    public static IEnumerable<object[]> Cases => ContractAssertionCatalog.Rows("default");

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task DefaultContractAssertion(int index, string name)
    {
        var actual = await ContractSuiteRunCache.GetAsync("default",
            check => ContractSuiteScenarios.RunDefaultAsync(check));
        ContractAssertionChecks.AssertCase(actual, index, name);
    }

    [Fact]
    public async Task DefaultAssertionCatalogMatchesExecutedScenario()
    {
        var expected = ContractAssertionCatalog.Load("default");
        var actual = await ContractSuiteRunCache.GetAsync("default",
            check => ContractSuiteScenarios.RunDefaultAsync(check));
        ContractAssertionChecks.AssertInventory(actual, expected);
    }
}

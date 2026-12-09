using Xunit;

public sealed class M4EnvironmentScenarioTests
{
    public static IEnumerable<object[]> Cases => ContractAssertionCatalog.Rows("m4-environments");

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task M4EnvironmentAssertion(int index, string name)
    {
        var actual = await ContractSuiteRunCache.GetAsync("m4-environments", check =>
        {
            M4EnvironmentRegistryCheck.Run(M4TestSupport.RepositoryRoot, check);
            return Task.CompletedTask;
        });
        ContractAssertionChecks.AssertCase(actual, index, name);
    }

    [Fact]
    public async Task AssertionCatalogMatchesExecutedScenario()
    {
        var expected = ContractAssertionCatalog.Load("m4-environments");
        var actual = await ContractSuiteRunCache.GetAsync("m4-environments", check =>
        {
            M4EnvironmentRegistryCheck.Run(M4TestSupport.RepositoryRoot, check);
            return Task.CompletedTask;
        });
        ContractAssertionChecks.AssertInventory(actual, expected);
    }
}

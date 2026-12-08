using Xunit;

public sealed class M4EnvironmentScenarioTests
{
    private static readonly string FixtureRoot = Path.Combine(M4TestSupport.RepositoryRoot,
        "tests", "fixtures", "m4", "contracts");

    [Theory]
    [InlineData("active")]
    [InlineData("completion")]
    [InlineData("stale")]
    [InlineData("duplicate")]
    [InlineData("denied")]
    public void EnvironmentK0Vectors(string caseName) =>
        M4EnvironmentRegistryCheck.RunK0Vectors(FixtureRoot, M4TestSupport.AssertCheck, caseName);

    [Fact]
    public void RegistryLifecycleAndDurability() => M4TestSupport.WithTemp("environment-registry", root =>
        M4EnvironmentRegistryCheck.RunRegistryScenarios(Path.Combine(root, "registry"), M4TestSupport.AssertCheck));

    [Fact]
    public void ApprovalCodesAreUniqueAndRestricted() => M4TestSupport.WithTemp("environment-codes", root =>
        M4EnvironmentRegistryCheck.VerifyApprovalCodes(Path.Combine(root, "codes"), M4TestSupport.AssertCheck));
}

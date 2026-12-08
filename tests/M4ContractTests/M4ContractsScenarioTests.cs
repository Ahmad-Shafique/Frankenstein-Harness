using Harness.Core.M4.Contracts;
using Xunit;

public sealed class M4ContractsScenarioTests
{
    private static readonly string FixtureRoot = Path.Combine(M4TestSupport.RepositoryRoot,
        "tests", "fixtures", "m4", "contracts");

    [Fact]
    public void ManifestSchemasCanonicalHashesAndFixtures()
    {
        M4TestSupport.AssertSelected(
            check => M4ContractsCheck.Run(M4TestSupport.RepositoryRoot, check),
            name => name.Contains("manifest", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("schema", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("canonical", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("fixture", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("identifiers")]
    [InlineData("capabilities")]
    [InlineData("cursor")]
    [InlineData("idempotency")]
    [InlineData("review")]
    [InlineData("notifications")]
    public void AreaBehaviorMatchesItsFixtureVectors(string area)
    {
        var check = M4TestSupport.AssertCheck;
        switch (area)
        {
            case "identifiers": M4ContractsCheck.VerifyIdentifiers(FixtureRoot, check); break;
            case "capabilities": M4ContractsCheck.VerifyCapabilities(FixtureRoot, check); break;
            case "cursor": M4ContractsCheck.VerifyCursor(FixtureRoot, check); break;
            case "idempotency": M4ContractsCheck.VerifyIdempotency(FixtureRoot, check); break;
            case "review": M4ContractsCheck.VerifyReview(FixtureRoot, check); break;
            case "notifications": M4ContractsCheck.VerifyNotifications(FixtureRoot, check); break;
            default: throw new ArgumentOutOfRangeException(nameof(area));
        }
    }

    [Fact]
    public void MutationGuardsKeepSecurityAndLifecycleFences()
    {
        M4ContractsCheck.VerifyMutationGuards(FixtureRoot, M4TestSupport.AssertCheck);
    }
}

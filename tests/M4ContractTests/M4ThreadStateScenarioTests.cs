using Harness.Core.M4.Contracts;
using Xunit;

public sealed class M4ThreadStateScenarioTests
{
    private static readonly string FixtureRoot = Path.Combine(M4TestSupport.RepositoryRoot,
        "tests", "fixtures", "m4", "contracts");
    private static readonly string[] VectorNames = ["active", "completion", "stale", "duplicate", "denied"];

    [Fact] public void AtomicJsonReplacement() => M4TestSupport.WithTemp("thread-atomic", root => M4ThreadStateContracts.VerifyAtomicJsonFile(root, M4TestSupport.AssertCheck));
    [Fact] public void LegacyActiveAndArchiveMigration() => M4TestSupport.WithTemp("thread-migration", root => M4ThreadStateContracts.VerifyLegacyActiveAndArchiveMigration(root, M4TestSupport.AssertCheck));
    [Fact] public void InterruptedMigrationCanRetry() => M4TestSupport.WithTemp("thread-migration-retry", root => M4ThreadStateContracts.VerifyInterruptedMigrationRetry(root, M4TestSupport.AssertCheck));
    [Fact] public void ConcurrentThreadsStayIsolated() => M4TestSupport.WithTemp("thread-isolation", root => M4ThreadStateContracts.VerifyConcurrentThreadsAndIsolation(root, M4TestSupport.AssertCheck));
    [Fact] public void UpstreamAutoSettleHoldPersists() => M4TestSupport.WithTemp("thread-hold", root => M4ThreadStateContracts.VerifyUpstreamAutoSettleHoldAndPersistence(root, M4TestSupport.AssertCheck));
    [Fact] public void ApprovalSurvivesDistinctResultSettlement() => M4TestSupport.WithTemp("thread-approval", root => M4ThreadStateContracts.VerifyApprovalSurvivesSettlingDistinctResult(root, M4TestSupport.AssertCheck));
    [Fact] public void AuthorizationUndoExpiryAndClientBinding() => M4TestSupport.WithTemp("thread-authorization", root => M4ThreadStateContracts.VerifyAuthorizationDenialsUndoExpiryAndClientBinding(root, M4TestSupport.AssertCheck));
    [Fact] public void RestartedDuplicateAndStaleRace() => M4TestSupport.WithTemp("thread-race", root => M4ThreadStateContracts.VerifyPostRestartDuplicateAndStaleRace(root, M4TestSupport.AssertCheck));

    [Theory]
    [MemberData(nameof(VectorCases))]
    public void PersistedReviewVector(string caseName) => M4TestSupport.WithTemp("thread-review-vector", root =>
        M4ThreadStateContracts.VerifyK0ReviewVectorsAgainstRealCoordinator(root, FixtureRoot, M4TestSupport.AssertCheck, caseName));

    [Theory]
    [MemberData(nameof(VectorCases))]
    public void PersistedIdempotencyVector(string caseName) => M4TestSupport.WithTemp("thread-idempotency-vector", root =>
        M4ThreadStateContracts.VerifyK0IdempotencyVectorsAgainstRealCoordinator(root, FixtureRoot, M4TestSupport.AssertCheck, caseName));

    [Theory]
    [MemberData(nameof(VectorCases))]
    public void PersistedCursorVector(string caseName) => M4TestSupport.WithTemp("thread-cursor-vector", root =>
        M4ThreadStateContracts.VerifyK0CursorVectorsAgainstRealCoordinator(root, FixtureRoot, M4TestSupport.AssertCheck, caseName));

    public static IEnumerable<object[]> VectorCases => VectorNames.Select(name => new object[] { name });
}

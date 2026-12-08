using Xunit;

public sealed class M4ReadingScenarioTests
{
    [Fact] public void LazyPositionsAndLiveAnchor() => M4TestSupport.WithTemp("reading-lazy", root => M4ReadingContracts.VerifyLazyPositionsAndLiveAnchor(root, M4TestSupport.AssertCheck));
    [Fact] public void DeepLinkCaptureRestoreAndCommit() => M4TestSupport.WithTemp("reading-deeplink", root => M4ReadingContracts.VerifyDeepLinkCaptureRestoreAndCommit(root, M4TestSupport.AssertCheck));
    [Fact] public void JumpToLatest() => M4TestSupport.WithTemp("reading-jump", root => M4ReadingContracts.VerifyJumpToLatest(root, M4TestSupport.AssertCheck));
    [Fact] public void ReconnectSuppressesRepeatedAnnouncements() => M4TestSupport.WithTemp("reading-reconnect", root => M4ReadingContracts.VerifyReconnectSuppressionAndAnnouncementDedupe(root, M4TestSupport.AssertCheck));
    [Fact] public void UndoLeavesNativeWorkUntouched() => M4TestSupport.WithTemp("reading-undo", root => M4ReadingContracts.VerifyUndoHappyPathAndNativeWorkUntouched(root, M4TestSupport.AssertCheck));
    [Fact] public void UndoExpiryAndReceiptReplay() => M4TestSupport.WithTemp("reading-expiry", root => M4ReadingContracts.VerifyUndoHardExpiryAndReceiptReplay(root, M4TestSupport.AssertCheck));
    [Fact] public void UndoCannotClearNewerCompletionOrDecision() => M4TestSupport.WithTemp("reading-stale-undo", root => M4ReadingContracts.VerifyUndoBarsNewerCompletionAndDecision(root, M4TestSupport.AssertCheck));
    [Fact] public void DeniedReadingReplayDoesNotExposeProjectionOrCursor() => M4TestSupport.WithTemp("reading-denied-replay", root => M4ReadingContracts.VerifyDeniedReceiptReplayCannotLeakProjection(root, M4TestSupport.AssertCheck));
    [Fact] public void TwoClientRacesConverge() => M4TestSupport.WithTemp("reading-races", root => M4ReadingContracts.VerifyTwoClientRacesConverge(root, M4TestSupport.AssertCheck));
    [Fact] public void PersistentActionRecoversReview() => M4TestSupport.WithTemp("reading-recover", root => M4ReadingContracts.VerifyRecoverReviewPersistentAction(root, M4TestSupport.AssertCheck));
    [Fact] public void RestartDurability() => M4TestSupport.WithTemp("reading-restart", root => M4ReadingContracts.VerifyRestartDurability(root, M4TestSupport.AssertCheck));
    [Fact] public void K0VectorReuse() => M4TestSupport.WithTemp("reading-k0", root => M4ReadingContracts.VerifyK0VectorReuse(root, M4TestSupport.AssertCheck));
}

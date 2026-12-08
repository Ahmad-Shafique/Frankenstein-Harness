using Harness.Core.M4.Contracts;

// H1 card-local contract check (contract M4/1).
// Part 1 replays the K0 fixture vectors for the areas H1 consumes (identifiers, cursor, idempotency)
// through the M4/1 reference evaluators. Part 2 exercises the coordinator-side environment registry
// in src/Coordinator/M4/Environments/ against the same invariants plus H1's additions: enrollment,
// second-device discovery, device approval, rename stability, reconnect cursor replay, offline
// refusal with draft retention, viewer revocation, account isolation, duplicate-enrollment
// idempotency, commandId idempotency, and durability across a registry reload.
// No network, no live account: deterministic in-memory/temp-directory execution only.
internal static class M4EnvironmentRegistryCheck
{
    private const string Owner = "acct-owner-001";
    private const string Foreign = "acct-foreign-777";
    private const string EnvA = "env-studio-7f3a";
    private const string EnvB = "env-studio-b1e4";
    private const string EnvC = "env-office-99c2";
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    public static void Run(string? explicitRoot, Action<bool, string> check)
    {
        var fixtureRoot = Path.Combine(ResolveRepoRoot(explicitRoot), "tests", "fixtures", "m4", "contracts");
        RunK0Vectors(fixtureRoot, check);
        var stateDirectory = Path.Combine(Path.GetTempPath(), $"harness-m4-environments-{Guid.NewGuid():N}");
        try
        {
            RunRegistryScenarios(Path.Combine(stateDirectory, "registry"), check);
            VerifyApprovalCodes(Path.Combine(stateDirectory, "approval-code-csprng"), check);
        }
        finally
        {
            if (Directory.Exists(stateDirectory)) Directory.Delete(stateDirectory, recursive: true);
        }
    }

    internal static void VerifyApprovalCodes(string root, Action<bool, string> check)
    {
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        var request = new M4ViewerRegistrationRequest(
            EnvironmentId: "env-same-approval-test",
            AccountId: Owner,
            ClientId: "client-same-approval-test",
            DeviceLabel: "Same device fixture",
            RequestedAt: T0.AddHours(1));

        string RegisterIn(string directory)
        {
            var registry = new M4EnvironmentRegistry(directory);
            registry.EnrollHost(new M4EnrollHostRequest(
                EnvironmentId: request.EnvironmentId,
                FriendlyName: "Approval test host",
                OwnerAccountId: Owner,
                EnrollmentSecret: "approval-test-secret",
                RequireDeviceApproval: true,
                EnrolledAt: T0));
            return registry.RegisterViewer(request).ApprovalCode!;
        }

        var firstCode = RegisterIn(Path.Combine(root, "first"));
        var secondCode = RegisterIn(Path.Combine(root, "second"));
        check(firstCode.Length == 8 && secondCode.Length == 8 && firstCode != secondCode &&
              firstCode.All(alphabet.Contains) && secondCode.All(alphabet.Contains),
            "m4-environments same environment/client/time registrations receive distinct random 8-character approval codes from the restricted alphabet");
    }

    // ---- Part 1 · K0 fixture vectors for H1-relevant areas ----------------

    internal static void RunK0Vectors(string fixtureRoot, Action<bool, string> check, string? selectedCase = null)
    {
        foreach (var caseName in M4ContractsCheckExposedCaseClasses
                     .Where(name => selectedCase == null || name == selectedCase))
        {
            var identifiers = LoadFixture<M4ContractFixture<M4IdentifiersScenarioInput, M4IdentifiersExpectation>>(
                fixtureRoot, "identifiers", caseName);
            var actualIdentifiers = M4ContractRules.EvaluateIdentifiers(identifiers.Input);
            check(M4CanonicalJson.Serialize(actualIdentifiers) == M4CanonicalJson.Serialize(identifiers.Expectation),
                $"m4-environments K0 identifiers vector holds: identifiers/{caseName}");

            var cursor = LoadFixture<M4ContractFixture<M4CursorScenarioInput, M4CursorExpectation>>(
                fixtureRoot, "cursor", caseName);
            var actualCursor = M4ContractRules.EvaluateCursorReplay(cursor.Input);
            check(actualCursor.Status == cursor.Expectation.Status &&
                  actualCursor.Events.Select(e => e.Sequence).SequenceEqual(cursor.Expectation.ExpectedFreshSequences) &&
                  actualCursor.NextCursor == cursor.Expectation.ExpectedNextCursor &&
                  actualCursor.DenialReasonCode == cursor.Expectation.DenialReasonCode,
                $"m4-environments K0 cursor vector holds: cursor/{caseName}");

            var idempotency = LoadFixture<M4ContractFixture<M4IdempotencyScenarioInput, M4IdempotencyExpectation>>(
                fixtureRoot, "idempotency", caseName);
            var actualReceipt = M4ContractRules.EvaluateCommandIdempotency(idempotency.Input);
            var expectedReceipt = idempotency.Expectation;
            check(actualReceipt.Outcome == expectedReceipt.Outcome &&
                  actualReceipt.ReceiptId == expectedReceipt.ExpectedReceiptId &&
                  actualReceipt.Deduplicated == expectedReceipt.Deduplicated &&
                  actualReceipt.EffectApplied == expectedReceipt.EffectApplied &&
                  actualReceipt.ReasonCode == expectedReceipt.ReasonCode,
                $"m4-environments K0 idempotency vector holds: idempotency/{caseName}");
        }

        // The two identifier invariants H1 must reproduce exactly.
        var duplicate = LoadFixture<M4ContractFixture<M4IdentifiersScenarioInput, M4IdentifiersExpectation>>(
            fixtureRoot, "identifiers", "duplicate");
        check(duplicate.Expectation.ExpectedDisplayLabels.SequenceEqual(["Studio PC (7f3a)", "Studio PC (b1e4)"]),
            "m4-environments K0 duplicate friendly names use the non-secret last-4 suffix");
        var stale = LoadFixture<M4ContractFixture<M4IdentifiersScenarioInput, M4IdentifiersExpectation>>(
            fixtureRoot, "identifiers", "stale");
        check(stale.Expectation.RenamePreservesIds &&
              stale.Expectation.ResolvedThreadKey == stale.Input.TargetThreadKey &&
              stale.Expectation.ResolvedNativeSessionId == "native-codex-s-91f2",
            "m4-environments K0 rename preserves the thread key and native session binding");
    }

    // ---- Part 2 · coordinator-side registry scenarios ----------------------

    internal static void RunRegistryScenarios(string stateDirectory, Action<bool, string> check)
    {
        var registry = new M4EnvironmentRegistry(stateDirectory);

        // 1. Enroll host A ("Studio PC") under the owner account.
        var enrollARequest = new M4EnrollHostRequest(
            EnvironmentId: EnvA, FriendlyName: "Studio PC", OwnerAccountId: Owner,
            EnrollmentSecret: "host-access-secret-7f3a", LabelSource: "hostname", EnrolledAt: T0);
        var enrolledA = registry.EnrollHost(enrollARequest);
        check(enrolledA is { Enrolled: true, AlreadyEnrolled: false, DenialReasonCode: null },
            "m4-environments enroll host A succeeds");
        var listingA = enrolledA.Host!;
        check(listingA.DisplayLabel == "Studio PC" && !listingA.SuffixApplied && listingA.ConnectionStatus == M4HostConnectionStatus.Online &&
              listingA.LastConfirmedAt == T0 && listingA.LastStateConfirmed && listingA.ActiveViewerCount == 0,
            "m4-environments single host displays its plain friendly name while online");

        // 2. Duplicate enrollment is idempotent; a different key may not claim the same ID.
        var reEnrolledA = registry.EnrollHost(enrollARequest with { EnrolledAt = T0.AddMinutes(1) });
        check(reEnrolledA is { Enrolled: true, AlreadyEnrolled: true, DenialReasonCode: null } &&
              reEnrolledA.Host!.LastConfirmedAt == T0.AddMinutes(1),
            "m4-environments duplicate enrollment with the same host key is idempotent and refreshes last-confirmed");
        check(registry.ListHosts(Owner).Count == 1, "m4-environments duplicate enrollment does not create a second row");
        var conflicting = registry.EnrollHost(new M4EnrollHostRequest(
            EnvironmentId: EnvA, FriendlyName: "Studio PC", OwnerAccountId: Owner,
            EnrollmentSecret: "attacker-key", EnrolledAt: T0.AddMinutes(2)));
        check(conflicting is { Enrolled: false, DenialReasonCode: "enrollment_conflict" } &&
              registry.ListHosts(Owner).Count == 1,
            "m4-environments a different enrollment key cannot claim an enrolled environment ID");

        // 3. Viewer registration on host A: raw credential returned exactly once.
        var v1 = registry.RegisterViewer(new M4ViewerRegistrationRequest(
            EnvironmentId: EnvA, AccountId: Owner, ClientId: "client-desktop-shell", DeviceLabel: "Studio PC",
            RequestedAt: T0.AddMinutes(3)));
        check(v1 is { Registered: true, PendingApproval: false, DenialReasonCode: null } &&
              v1.RawViewerToken is { Length: > 0 } && v1.ViewerTokenId is { Length: > 0 },
            "m4-environments viewer registration returns the raw credential once");
        var v1Again = registry.RegisterViewer(new M4ViewerRegistrationRequest(
            EnvironmentId: EnvA, AccountId: Owner, ClientId: "client-desktop-shell", DeviceLabel: "Studio PC",
            RequestedAt: T0.AddMinutes(4)));
        check(v1Again.AlreadyRegistered && v1Again.RawViewerToken == null && v1Again.ViewerTokenId == v1.ViewerTokenId,
            "m4-environments viewer re-registration is idempotent metadata without re-issuing the raw credential");
        check(registry.AuthorizeActor(EnvA, Owner, "client-desktop-shell", "Studio PC", v1.RawViewerToken) is
                { Allowed: true, DenialReasonCode: null },
            "m4-environments the minted viewer token authorizes its device");
        check(registry.AuthorizeActor(EnvA, Owner, "client-spoofed", "Studio PC", v1.RawViewerToken) is
                { Allowed: false, DenialReasonCode: "client_mismatch", Actor: null },
            "m4-environments a viewer token cannot authorize a different ClientId");
        check(registry.AuthorizeActor(EnvA, Owner, "client-desktop-shell", "Studio PC", "cv1.not-a-real-token") is
                { Allowed: false, DenialReasonCode: "viewer_revoked" },
            "m4-environments an unknown viewer token fails closed as viewer_revoked");

        // Second viewer on host A stays registered alongside the first (other devices unaffected later).
        var v2 = registry.RegisterViewer(new M4ViewerRegistrationRequest(
            EnvironmentId: EnvA, AccountId: Owner, ClientId: "client-tablet-shell", DeviceLabel: "iPad Pro",
            RequestedAt: T0.AddMinutes(5)));
        check(v2 is { Registered: true, PendingApproval: false } && v2.ViewerTokenId != v1.ViewerTokenId,
            "m4-environments a second viewer on the same host receives its own grant");

        // 4. Host B requires owner approval of new devices (10-minute approval code).
        var enrolledB = registry.EnrollHost(new M4EnrollHostRequest(
            EnvironmentId: EnvB, FriendlyName: "Studio PC", OwnerAccountId: Owner,
            EnrollmentSecret: "host-access-secret-b1e4", RequireDeviceApproval: true,
            IsCurrentDevice: false, EnrolledAt: T0.AddMinutes(6)));
        check(enrolledB is { Enrolled: true, DenialReasonCode: null }, "m4-environments enroll host B succeeds");
        var labels = registry.ListHosts(Owner).Select(host => host.DisplayLabel).ToArray();
        check(labels.SequenceEqual(["Studio PC (7f3a)", "Studio PC (b1e4)"]),
            "m4-environments two hosts sharing a friendly name get distinct last-4 suffixes");

        var pendingPhone = registry.RegisterViewer(new M4ViewerRegistrationRequest(
            EnvironmentId: EnvB, AccountId: Owner, ClientId: "client-phone-companion", DeviceLabel: "Pixel 9",
            RequestedAt: T0.AddMinutes(7)));
        check(pendingPhone is { Registered: true, PendingApproval: true, RawViewerToken: null } &&
              pendingPhone.ApprovalCode is { Length: 8 } &&
              pendingPhone.ApprovalCodeExpiresAt == T0.AddMinutes(17),
            "m4-environments unapproved second device stays pending with a 10-minute approval code");
        var wrongApprove = registry.ApproveViewer(new M4ViewerApprovalRequest(
            EnvironmentId: EnvB, ApprovalCode: "ZZZZZZZZ", ApprovedByAccountId: Owner, ApprovedAt: T0.AddMinutes(8)));
        check(wrongApprove is { Approved: false, DenialReasonCode: "approval_code_invalid" },
            "m4-environments a wrong approval code is refused");
        var lateApprove = registry.ApproveViewer(new M4ViewerApprovalRequest(
            EnvironmentId: EnvB, ApprovalCode: pendingPhone.ApprovalCode!, ApprovedByAccountId: Owner,
            ApprovedAt: T0.AddMinutes(18)));
        check(lateApprove is { Approved: false, DenialReasonCode: "approval_code_invalid" },
            "m4-environments an expired approval code is refused");
        var pendingAgain = registry.RegisterViewer(new M4ViewerRegistrationRequest(
            EnvironmentId: EnvB, AccountId: Owner, ClientId: "client-phone-companion", DeviceLabel: "Pixel 9",
            RequestedAt: T0.AddMinutes(7)));
        check(pendingAgain.AlreadyRegistered && pendingAgain.ApprovalCode == pendingPhone.ApprovalCode,
            "m4-environments re-registering a pending client returns the same pending code");
        var approvedPhone = registry.ApproveViewer(new M4ViewerApprovalRequest(
            EnvironmentId: EnvB, ApprovalCode: pendingPhone.ApprovalCode!, ApprovedByAccountId: Owner,
            ApprovedAt: T0.AddMinutes(9)));
        check(approvedPhone is { Approved: true, DenialReasonCode: null, RawViewerToken: not null } &&
              approvedPhone.DeviceLabel == "Pixel 9",
            "m4-environments owner approval mints the viewer credential (creation-only response)");
        check(registry.ListViewers(EnvB, Owner).Single(viewer => viewer.ClientId == "client-phone-companion").Status == "active",
            "m4-environments viewer listings expose active status metadata only");

        // 5. Host C carries an explicit disambiguator.
        var enrolledC = registry.EnrollHost(new M4EnrollHostRequest(
            EnvironmentId: EnvC, FriendlyName: "Studio PC", OwnerAccountId: Owner,
            EnrollmentSecret: "host-access-secret-99c2", Disambiguator: "home",
            IsCurrentDevice: false, EnrolledAt: T0.AddMinutes(10)));
        check(enrolledC.Host!.DisplayLabel == "Studio PC (home)",
            "m4-environments an explicit disambiguator overrides the last-4 default");
        labels = registry.ListHosts(Owner).Select(host => host.DisplayLabel).ToArray();
        check(labels.SequenceEqual(["Studio PC (7f3a)", "Studio PC (b1e4)", "Studio PC (home)"]),
            "m4-environments three colliding friendly names keep distinct stable suffixes");

        // 6. Rename changes only the label; suffix values and the binding stay stable.
        var rename = registry.RenameHost(new M4RenameHostRequest(EnvA, "Editing Rig", Owner, T0.AddMinutes(11)));
        check(rename is { Applied: true, DenialReasonCode: null } &&
              rename.RenameEvent is { PreviousFriendlyName: "Studio PC", NewFriendlyName: "Editing Rig" } &&
              rename.Host!.EnvironmentId == EnvA,
            "m4-environments rename updates the label and returns the rename event without touching the binding");
        labels = registry.ListHosts(Owner).Select(host => host.DisplayLabel).ToArray();
        check(labels.SequenceEqual(["Editing Rig", "Studio PC (b1e4)", "Studio PC (home)"]),
            "m4-environments renaming one host drops its suffix while the others keep theirs");
        check(registry.AuthorizeActor(EnvA, Owner, "client-desktop-shell", "Studio PC", v1.RawViewerToken).Allowed,
            "m4-environments rename keeps viewer grants valid");
        var renameBack = registry.RenameHost(new M4RenameHostRequest(EnvA, "Studio PC", Owner, T0.AddMinutes(12)));
        labels = registry.ListHosts(Owner).Select(host => host.DisplayLabel).ToArray();
        check(renameBack.Applied && labels.SequenceEqual(["Studio PC (7f3a)", "Studio PC (b1e4)", "Studio PC (home)"]),
            "m4-environments suffixes are stable across rename cycles (derived from the environmentId, not list order)");
        check(registry.RenameHost(new M4RenameHostRequest(EnvA, "Renamed", Foreign, T0.AddMinutes(13))) is
                { Applied: false, DenialReasonCode: "account_mismatch" },
            "m4-environments a foreign account cannot rename a host");

        // 7. Second-device discovery and account isolation.
        var ownerHosts = registry.ListHosts(Owner);
        check(ownerHosts.Count == 3 &&
              ownerHosts.Single(host => host.EnvironmentId == EnvB).RequireDeviceApproval &&
              ownerHosts.All(host => host.OwnerAccountId == Owner),
            "m4-environments a signed-in account discovers its enrolled hosts with friendly names");
        check(registry.ListHosts(Foreign).Count == 0,
            "m4-environments a foreign account cannot discover any host (account isolation)");
        check(registry.GetOfflineState(EnvA, Foreign) is { Found: false, DenialReasonCode: "account_mismatch" },
            "m4-environments a foreign account cannot read host state");

        // 8. Reconnect with cursor replay: zero duplicates after reconnect.
        var threadKey = new M4ThreadKey(EnvA, "thread-0001");
        var hostEvents = Enumerable.Range(1, 5).Select(sequence => new M4ThreadEvent(
            threadKey, sequence, "seg-0001", "agent_message", $"event {sequence}",
            T0.AddSeconds(sequence))).ToArray();
        var v2Context = registry.AuthorizeActor(EnvA, Owner, "client-tablet-shell", "iPad Pro", v2.RawViewerToken);
        check(v2Context.Allowed, "m4-environments the second viewer authorizes before the replay");
        var replayAfterReconnect = M4ContractRules.EvaluateCursorReplay(new M4CursorScenarioInput(
            HostOwnerAccountId: Owner, EarliestAvailableSequence: 1, LatestSequence: 5,
            HostEvents: hostEvents,
            Request: new M4CursorReplayRequest(threadKey, v2Context.Actor!, ClientLastSequence: 2)));
        check(replayAfterReconnect is { Status: M4ReplayStatus.Ok, GapDetected: false } &&
              replayAfterReconnect.Events.Select(e => e.Sequence).SequenceEqual([3, 4, 5]) &&
              replayAfterReconnect.NextCursor == 5,
            "m4-environments reconnect replay returns exactly the missing sequences");
        var replayUpToDate = M4ContractRules.EvaluateCursorReplay(new M4CursorScenarioInput(
            HostOwnerAccountId: Owner, EarliestAvailableSequence: 1, LatestSequence: 5,
            HostEvents: hostEvents,
            Request: new M4CursorReplayRequest(threadKey, v2Context.Actor!, ClientLastSequence: 5,
                ClientAppliedSequences: [1, 2, 3, 4, 5])));
        check(replayUpToDate is { Status: M4ReplayStatus.UpToDate } && replayUpToDate.Events.Length == 0,
            "m4-environments an up-to-date client receives zero duplicate events");

        // 9. Offline transition: last-confirmed stays visible; live commands refused; draft retained.
        registry.MarkHostOffline(EnvA, T0.AddMinutes(20));
        var offlineListing = registry.ListHosts(Owner).Single(host => host.EnvironmentId == EnvA);
        check(offlineListing is { ConnectionStatus: M4HostConnectionStatus.Offline, LastStateConfirmed: false } &&
              offlineListing.LastConfirmedAt == T0.AddMinutes(1),
            "m4-environments offline rows keep the last-confirmed timestamp visible");
        var offlineState = registry.GetOfflineState(EnvA, Owner);
        check(offlineState is { Found: true, DenialReasonCode: null } &&
              offlineState.State is { RegistrationRetained: true, CachedProjectionsReadable: true },
            "m4-environments offline state retains the registration and readable cached projections");
        var v1Context = registry.AuthorizeActor(EnvA, Owner, "client-desktop-shell", "Studio PC", v1.RawViewerToken);
        check(v1Context.Allowed, "m4-environments reads stay authorized while the host is offline");
        var offlineCommand = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1001", ThreadKey: threadKey,
            Actor: v1Context.Actor!, Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(21)), "rcpt-h1-1");
        check(offlineCommand.Receipt.Outcome == M4CommandOutcome.RejectedUnavailable &&
              offlineCommand.Receipt.ReasonCode == "host_offline" &&
              !offlineCommand.Receipt.EffectApplied && offlineCommand.RetainLocalDraft &&
              offlineCommand.HostLastConfirmedAt == T0.AddMinutes(1),
            "m4-environments live commands are refused offline with a usable reason and the draft is retained");
        var offlineRetry = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1001", ThreadKey: threadKey,
            Actor: v1Context.Actor!, Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(22)), "rcpt-h1-2");
        check(offlineRetry.Receipt.Outcome == M4CommandOutcome.RejectedUnavailable &&
              !offlineRetry.Receipt.Deduplicated && !offlineRetry.Receipt.EffectApplied,
            "m4-environments offline refusals are not queued and do not consume the commandId");
        var hostLocalCommand = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1002", ThreadKey: threadKey,
            Actor: new M4ActorContext(Owner, "coordinator-host", "Studio PC", ViewerTokenId: null, ViewerRevoked: false),
            Kind: M4CommandKind.ResyncThread, IssuedAt: T0.AddMinutes(23)), "rcpt-h1-3");
        check(hostLocalCommand.Receipt.Outcome == M4CommandOutcome.Applied && hostLocalCommand.Receipt.EffectApplied,
            "m4-environments the host-local coordinator keeps executing while clients see the host offline");

        // 10. Back online: the refused commandId applies once, then replays identically.
        registry.MarkHostOnline(EnvA, T0.AddMinutes(24));
        var applied = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1001", ThreadKey: threadKey,
            Actor: v1Context.Actor!, Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(25)), "rcpt-h1-4");
        check(applied.Receipt is { Outcome: M4CommandOutcome.Applied, Deduplicated: false, EffectApplied: true } &&
              applied.Receipt.ReceiptId == "rcpt-h1-4",
            "m4-environments the previously refused command applies once the host is back online");
        var replayed = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1001", ThreadKey: threadKey,
            Actor: v1Context.Actor!, Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(26)), "rcpt-h1-5");
        check(replayed.Receipt.Outcome == M4CommandOutcome.Replayed && replayed.Receipt.Deduplicated &&
              !replayed.Receipt.EffectApplied && replayed.Receipt.ReceiptId == applied.Receipt.ReceiptId,
            "m4-environments retrying a settled commandId returns the same receiptId with no second effect");

        // 11. Command-gate denials: contract version, unknown environment, foreign account.
        var wrongVersion = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: "M4/9", CommandId: "cmd-h1-1003", ThreadKey: threadKey,
            Actor: v1Context.Actor!, Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(27)), "rcpt-h1-6");
        check(wrongVersion.Receipt is { Outcome: M4CommandOutcome.RejectedDenied, ReasonCode: "contract_version_mismatch" },
            "m4-environments commands declaring an unknown contract version are refused");
        var unknownEnvironment = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1004",
            ThreadKey: new M4ThreadKey("env-unknown", "thread-0001"),
            Actor: v1Context.Actor!, Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(28)), "rcpt-h1-7");
        check(unknownEnvironment.Receipt is { Outcome: M4CommandOutcome.RejectedDenied, ReasonCode: "environment_not_found" },
            "m4-environments commands for an unenrolled environment are refused");
        var foreignCommand = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1005", ThreadKey: threadKey,
            Actor: new M4ActorContext(Foreign, "client-attacker", "Attacker", ViewerTokenId: null, ViewerRevoked: false),
            Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(29)), "rcpt-h1-8");
        check(foreignCommand.Receipt is { Outcome: M4CommandOutcome.RejectedDenied, ReasonCode: "account_mismatch" } &&
              !foreignCommand.Receipt.EffectApplied,
            "m4-environments a foreign account cannot dispatch commands against another account's host");

        // 12. Revocation cuts event + command access at once; other viewers continue.
        var revoked = registry.RevokeViewer(new M4ViewerRevocationRequest(EnvA, v1.ViewerTokenId!, Owner, T0.AddMinutes(30)));
        check(revoked is { Revoked: true, AlreadyRevoked: false, DenialReasonCode: null },
            "m4-environments owner revokes the desktop viewer");
        check(registry.AuthorizeActor(EnvA, Owner, "client-desktop-shell", "Studio PC", v1.RawViewerToken) is
                { Allowed: false, DenialReasonCode: "viewer_revoked" },
            "m4-environments the revoked raw token fails closed immediately");
        var afterRevocation = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1006", ThreadKey: threadKey,
            Actor: v1Context.Actor!, Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(31)), "rcpt-h1-9");
        check(afterRevocation.Receipt is { Outcome: M4CommandOutcome.RejectedDenied, ReasonCode: "viewer_revoked" } &&
              !afterRevocation.Receipt.EffectApplied,
            "m4-environments the registry (not the caller's cached flag) cuts revoked command access at once");
        var retryAfterRevocation = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1006", ThreadKey: threadKey,
            Actor: v2Context.Actor!, Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(31)), "rcpt-h1-9-retry");
        check(retryAfterRevocation.Receipt is { Outcome: M4CommandOutcome.Applied, EffectApplied: true,
                  ReceiptId: "rcpt-h1-9-retry" },
            "m4-environments a revoked denial does not reserve the command ID or persist an applied receipt");
        var revokedReplay = M4ContractRules.EvaluateCursorReplay(new M4CursorScenarioInput(
            HostOwnerAccountId: Owner, EarliestAvailableSequence: 1, LatestSequence: 5,
            HostEvents: hostEvents,
            Request: new M4CursorReplayRequest(threadKey,
                v1Context.Actor! with { ViewerRevoked = true }, ClientLastSequence: 2)));
        check(revokedReplay is { Status: M4ReplayStatus.Denied } && revokedReplay.Events.Length == 0 &&
              revokedReplay.DenialReasonCode == "viewer_revoked",
            "m4-environments a revoked viewer receives zero replay events");
        var otherViewerCommand = registry.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1007", ThreadKey: threadKey,
            Actor: v2Context.Actor!, Kind: M4CommandKind.UpdateReadPosition, IssuedAt: T0.AddMinutes(32)), "rcpt-h1-10");
        check(otherViewerCommand.Receipt.Outcome == M4CommandOutcome.Applied,
            "m4-environments other viewers on the same host continue unaffected by the revocation");
        var revokeAgain = registry.RevokeViewer(new M4ViewerRevocationRequest(EnvA, v1.ViewerTokenId!, Owner, T0.AddMinutes(33)));
        check(revokeAgain is { Revoked: true, AlreadyRevoked: true },
            "m4-environments revoking an already-revoked viewer is idempotent");
        check(registry.RevokeViewer(new M4ViewerRevocationRequest(EnvA, "vtok-missing", Owner, T0.AddMinutes(33))) is
                { Revoked: false, DenialReasonCode: "viewer_not_found" } &&
              registry.RevokeViewer(new M4ViewerRevocationRequest(EnvA, v2.ViewerTokenId!, Foreign, T0.AddMinutes(33))) is
                { Revoked: false, DenialReasonCode: "account_mismatch" },
            "m4-environments revocation requires the owner account and refuses unknown token ids");
        var rePaired = registry.RegisterViewer(new M4ViewerRegistrationRequest(
            EnvironmentId: EnvA, AccountId: Owner, ClientId: "client-desktop-shell", DeviceLabel: "Studio PC",
            RequestedAt: T0.AddMinutes(34)));
        check(rePaired is { Registered: true, AlreadyRegistered: false, RawViewerToken: not null } &&
              rePaired.ViewerTokenId != v1.ViewerTokenId,
            "m4-environments a revoked client re-pairs only through a fresh grant");
        check(registry.AuthorizeActor(EnvA, Owner, "client-desktop-shell", "Studio PC", v1.RawViewerToken) is
                { Allowed: false, DenialReasonCode: "viewer_revoked" } &&
              registry.AuthorizeActor(EnvA, Owner, "client-desktop-shell", "Studio PC", rePaired.RawViewerToken).Allowed,
            "m4-environments the old token stays revoked while the fresh grant works");
        check(registry.RegisterViewer(new M4ViewerRegistrationRequest(
                EnvironmentId: EnvA, AccountId: Foreign, ClientId: "client-attacker", DeviceLabel: "Attacker",
                RequestedAt: T0.AddMinutes(35))) is { Registered: false, DenialReasonCode: "account_mismatch" },
            "m4-environments a foreign account cannot mint a viewer grant on another account's host");

        // 13. Durability: a reloaded registry keeps receipts, revocations, and labels.
        var reloaded = new M4EnvironmentRegistry(stateDirectory);
        var revokedAfterReload = reloaded.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1001", ThreadKey: threadKey,
            Actor: v1Context.Actor!, Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(36)), "rcpt-h1-11");
        check(revokedAfterReload.Receipt is { Outcome: M4CommandOutcome.RejectedDenied, ReasonCode: "viewer_revoked" },
            "m4-environments authorization still rejects a revoked viewer before receipt replay after reload");
        var reloadedReplay = reloaded.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current, CommandId: "cmd-h1-1001", ThreadKey: threadKey,
            Actor: v2Context.Actor!, Kind: M4CommandKind.SubmitTurn, IssuedAt: T0.AddMinutes(36)), "rcpt-h1-12");
        check(reloadedReplay.Receipt.Outcome == M4CommandOutcome.Replayed &&
              reloadedReplay.Receipt.Deduplicated && !reloadedReplay.Receipt.EffectApplied &&
              reloadedReplay.Receipt.ReceiptId == applied.Receipt.ReceiptId,
            "m4-environments settled receipts survive a registry reload and still dedupe");
        check(reloaded.AuthorizeActor(EnvA, Owner, "client-desktop-shell", "Studio PC", v1.RawViewerToken) is
                { Allowed: false, DenialReasonCode: "viewer_revoked" },
            "m4-environments revocations survive a registry reload");
        var reloadedListing = reloaded.ListHosts(Owner).Single(host => host.EnvironmentId == EnvB);
        check(reloadedListing.DisplayLabel == "Studio PC (b1e4)" && reloadedListing.RequireDeviceApproval,
            "m4-environments enrollments, labels, and the approval policy survive a registry reload");
        check(reloaded.GetOfflineState(EnvB, Owner).State!.LastConfirmedAt == T0.AddMinutes(6),
            "m4-environments the last-confirmed anchor survives a registry reload");
    }

    private static readonly string[] M4ContractsCheckExposedCaseClasses = ["active", "completion", "stale", "duplicate", "denied"];

    private static T LoadFixture<T>(string fixtureRoot, string area, string caseName)
    {
        var path = Path.Combine(fixtureRoot, area, $"{caseName}.json");
        return M4ContractJson.Deserialize<T>(File.ReadAllText(path));
    }

    private static string ResolveRepoRoot(string? explicitRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            return Path.GetFullPath(explicitRoot);
        }
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "docs", "contracts", "m4", "manifest.sha256")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate repository root containing docs/contracts/m4/manifest.sha256.");
    }
}

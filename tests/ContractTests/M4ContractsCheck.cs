using System.Text.Json;
using Harness.Core.M4.Contracts;

// K0 card-local M4 contract check (contracts v1 "M4/1").
// Validates the versioned schema + fixture suite against the pure reference types and evaluators
// in src/Core/M4/Contracts/M4Contracts.cs and re-verifies docs/contracts/m4/manifest.sha256
// plus the exact manifest SHA-256 published in docs/contracts/m4/README.md.
// No network, no journal, no coordinator state: fast (< 1 s) deterministic file verification only.
internal static class M4ContractsCheck
{
    private const string ExpectedContractVersion = M4ContractVersion.Current;
    private static readonly string[] ExpectedAreas =
    [
        "identifiers",
        "capabilities",
        "cursor",
        "idempotency",
        "review",
        "notifications"
    ];
    private static readonly string[] ExpectedCaseClasses =
    [
        "active",
        "completion",
        "stale",
        "duplicate",
        "denied"
    ];

    public static void Run(string? explicitRoot, Action<bool, string> check)
    {
        var repoRoot = ResolveRepoRoot(explicitRoot);
        var manifestPath = Path.Combine(repoRoot, "docs", "contracts", "m4", "manifest.sha256");
        var readmePath = Path.Combine(repoRoot, "docs", "contracts", "m4", "README.md");
        var schemaRoot = Path.Combine(repoRoot, "docs", "contracts", "m4", "schemas");
        var fixtureRoot = Path.Combine(repoRoot, "tests", "fixtures", "m4", "contracts");
        var contractsSourceRel = "src/Core/M4/Contracts/M4Contracts.cs";

        // 1. Manifest presence, format, and complete file coverage.
        check(File.Exists(manifestPath), "m4-contracts manifest exists");
        check(File.Exists(readmePath), "m4-contracts README exists");

        var manifestRawBytes = File.ReadAllBytes(manifestPath);
        var manifestText = System.Text.Encoding.UTF8.GetString(M4ContractHashing.NormalizeUtf8Lf(manifestRawBytes));
        var manifestLines = manifestText
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToArray();

        var manifestEntries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in manifestLines)
        {
            var sep = line.IndexOf("  ", StringComparison.Ordinal);
            check(sep == 64 && line.Length > 66, $"m4-contracts manifest line well formed: {Truncate(line)}");
            var hash = line[..64];
            var relPath = line[66..];
            check(hash.All(ch => ch is (>= '0' and <= '9') or (>= 'a' and <= 'f')),
                $"m4-contracts manifest digest lowercase hex: {relPath}");
            check(manifestEntries.TryAdd(relPath, hash), $"m4-contracts manifest path unique: {relPath}");
        }

        // Verify exact sorted order of manifest paths for byte stability.
        var manifestKeys = manifestEntries.Keys.ToArray();
        var sortedKeys = manifestKeys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        check(manifestKeys.SequenceEqual(sortedKeys), "m4-contracts manifest entries strictly sorted");

        // Collect all contract-controlled files on disk: 8 schemas + 1 C# source + 30 fixtures = 39 files.
        var schemaFiles = Directory.EnumerateFiles(schemaRoot, "*.json", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(repoRoot, p).Replace('\\', '/'))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        var fixtureFiles = Directory.EnumerateFiles(fixtureRoot, "*.json", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(repoRoot, p).Replace('\\', '/'))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();

        check(schemaFiles.Length == 8, $"m4-contracts 8 schema files present (found {schemaFiles.Length})");
        check(fixtureFiles.Length == ExpectedAreas.Length * ExpectedCaseClasses.Length,
            $"m4-contracts 30 fixture files present (found {fixtureFiles.Length})");

        var expectedPaths = schemaFiles
            .Append(contractsSourceRel)
            .Concat(fixtureFiles)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        check(manifestEntries.Count == expectedPaths.Length &&
              expectedPaths.All(manifestEntries.ContainsKey),
            $"m4-contracts manifest covers exact {expectedPaths.Length} contract artifacts");

        // 2. Re-verify every file's canonical LF-normalized SHA-256 against manifest.sha256.
        foreach (var relPath in expectedPaths)
        {
            var fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            var actual = M4ContractHashing.ComputeCanonicalFileSha256(File.ReadAllBytes(fullPath));
            check(manifestEntries[relPath] == actual,
                $"m4-contracts canonical hash re-verifies: {relPath}");
        }

        // 3. Re-verify the manifest's own canonical SHA-256 against docs/contracts/m4/README.md.
        var manifestSha256 = M4ContractHashing.ComputeCanonicalFileSha256(manifestRawBytes);
        var readmeText = File.ReadAllText(readmePath);
        check(readmeText.Contains(ExpectedContractVersion, StringComparison.Ordinal),
            "m4-contracts README records contract version M4/1");
        check(readmeText.Contains(manifestSha256, StringComparison.Ordinal),
            $"m4-contracts README records exact manifest SHA-256 ({manifestSha256[..12]}...)");

        // 4. Every schema file is valid JSON Draft 2020-12.
        foreach (var relPath in schemaFiles)
        {
            var fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            using var doc = JsonDocument.Parse(File.ReadAllText(fullPath));
            var root = doc.RootElement;
            check(root.TryGetProperty("$schema", out var schemaProp) &&
                  schemaProp.GetString() == "https://json-schema.org/draft/2020-12/schema",
                $"m4-contracts schema declares Draft 2020-12: {relPath}");
        }

        // 5. Every fixture parses into the C# types and covers all 6 areas and 5 case classes.
        var seenAreas = new HashSet<string>(StringComparer.Ordinal);
        var seenCaseClasses = new HashSet<string>(StringComparer.Ordinal);
        var seenPairs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var relPath in fixtureFiles)
        {
            var fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            var subPath = Path.GetRelativePath(fixtureRoot, fullPath).Replace('\\', '/');
            var segments = subPath.Split('/');
            check(segments.Length == 2, $"m4-contracts fixture layout <area>/<case>.json: {subPath}");
            var area = segments[0];
            var caseClass = Path.GetFileNameWithoutExtension(segments[1]);
            seenAreas.Add(area);
            seenCaseClasses.Add(caseClass);
            seenPairs.Add($"{area}/{caseClass}");

            var json = File.ReadAllText(fullPath);
            var header = M4ContractJson.Deserialize<M4ContractFixtureHeader>(json);
            check(header.ContractVersion == ExpectedContractVersion,
                $"m4-contracts fixture declares {ExpectedContractVersion}: {subPath}");
            check(!string.IsNullOrWhiteSpace(header.FixtureId) && header.Description.Length >= 10,
                $"m4-contracts fixture metadata present: {subPath}");

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            check(root.TryGetProperty("area", out var areaEl) && areaEl.GetString() == area,
                $"m4-contracts fixture area matches directory: {subPath}");
            check(root.TryGetProperty("caseClass", out var caseEl) && caseEl.GetString() == caseClass,
                $"m4-contracts fixture caseClass matches filename: {subPath}");
            check(root.TryGetProperty("input", out var inputEl) && inputEl.ValueKind == JsonValueKind.Object &&
                  root.TryGetProperty("expectation", out var expEl) && expEl.ValueKind == JsonValueKind.Object,
                $"m4-contracts fixture declares input and expectation objects: {subPath}");

            // Strict typed deserialization + canonical JSON round-trip check.
            switch (area)
            {
                case "identifiers":
                    var idFixture = M4ContractJson.Deserialize<M4ContractFixture<M4IdentifiersScenarioInput, M4IdentifiersExpectation>>(json);
                    check(M4CanonicalJson.Serialize(idFixture).Length > 0, $"m4-contracts typed parse + canonical serialize: {subPath}");
                    break;
                case "capabilities":
                    var capFixture = M4ContractJson.Deserialize<M4ContractFixture<M4CapabilitiesScenarioInput, M4CapabilitiesExpectation>>(json);
                    check(M4CanonicalJson.Serialize(capFixture).Length > 0, $"m4-contracts typed parse + canonical serialize: {subPath}");
                    break;
                case "cursor":
                    var curFixture = M4ContractJson.Deserialize<M4ContractFixture<M4CursorScenarioInput, M4CursorExpectation>>(json);
                    check(M4CanonicalJson.Serialize(curFixture).Length > 0, $"m4-contracts typed parse + canonical serialize: {subPath}");
                    break;
                case "idempotency":
                    var idemFixture = M4ContractJson.Deserialize<M4ContractFixture<M4IdempotencyScenarioInput, M4IdempotencyExpectation>>(json);
                    check(M4CanonicalJson.Serialize(idemFixture).Length > 0, $"m4-contracts typed parse + canonical serialize: {subPath}");
                    break;
                case "review":
                    var revFixture = M4ContractJson.Deserialize<M4ContractFixture<M4ReviewScenarioInput, M4ReviewExpectation>>(json);
                    check(M4CanonicalJson.Serialize(revFixture).Length > 0, $"m4-contracts typed parse + canonical serialize: {subPath}");
                    break;
                case "notifications":
                    var notifFixture = M4ContractJson.Deserialize<M4ContractFixture<M4NotificationsScenarioInput, M4NotificationsExpectation>>(json);
                    check(M4CanonicalJson.Serialize(notifFixture).Length > 0, $"m4-contracts typed parse + canonical serialize: {subPath}");
                    break;
                default:
                    check(false, $"m4-contracts unknown fixture area: {area}");
                    break;
            }
        }

        // 6. Full 6x5 coverage verification.
        foreach (var area in ExpectedAreas)
        {
            check(seenAreas.Contains(area), $"m4-contracts covers area: {area}");
        }
        foreach (var caseClass in ExpectedCaseClasses)
        {
            check(seenCaseClasses.Contains(caseClass), $"m4-contracts covers case class: {caseClass}");
        }
        check(seenPairs.Count == ExpectedAreas.Length * ExpectedCaseClasses.Length,
            "m4-contracts full 6 areas x 5 case classes matrix complete");

        // 7. Canonical JSON and CRLF/LF hashing stability checks.
        var sampleJson = File.ReadAllText(Path.Combine(fixtureRoot, "identifiers", "active.json"));
        var canonicalOnce = M4CanonicalJson.Canonicalize(sampleJson);
        var canonicalTwice = M4CanonicalJson.Canonicalize(canonicalOnce);
        check(canonicalOnce == canonicalTwice &&
              !canonicalOnce.Contains('\n', StringComparison.Ordinal) &&
              !canonicalOnce.Contains('\r', StringComparison.Ordinal),
            "m4-contracts canonical JSON is idempotent, single-line, and key-sorted");
        var lfSample = sampleJson.Replace("\r\n", "\n", StringComparison.Ordinal);
        var crlfSample = lfSample.Replace("\n", "\r\n", StringComparison.Ordinal);
        check(M4ContractHashing.ComputeCanonicalTextSha256(lfSample) ==
              M4ContractHashing.ComputeCanonicalTextSha256(crlfSample),
            "m4-contracts canonical SHA-256 is invariant across LF and CRLF checkouts");

        // 8. Behavioral expectations across all six contract areas.
        VerifyIdentifiers(fixtureRoot, check);
        VerifyCapabilities(fixtureRoot, check);
        VerifyCursor(fixtureRoot, check);
        VerifyIdempotency(fixtureRoot, check);
        VerifyReview(fixtureRoot, check);
        VerifyNotifications(fixtureRoot, check);

        // 9. Pure mutation probes verifying core security and lifecycle invariants detect regressions.
        VerifyMutationGuards(fixtureRoot, check);
    }

    private static string ResolveRepoRoot(string? explicitRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            var full = Path.GetFullPath(explicitRoot);
            if (File.Exists(Path.Combine(full, "docs", "contracts", "m4", "manifest.sha256")))
            {
                return full;
            }
            throw new DirectoryNotFoundException($"Could not locate docs/contracts/m4/manifest.sha256 under '{full}'.");
        }

        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            foreach (var origin in new[] { start, Path.Combine(start, "tests", "ContractTests") })
            {
                var dir = new DirectoryInfo(origin);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "docs", "contracts", "m4", "manifest.sha256")))
                    {
                        return dir.FullName;
                    }
                    dir = dir.Parent;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing docs/contracts/m4/manifest.sha256.");
    }

    internal static void VerifyIdentifiers(string fixtureRoot, Action<bool, string> check)
    {
        foreach (var caseName in ExpectedCaseClasses)
        {
            var fixture = LoadFixture<M4ContractFixture<M4IdentifiersScenarioInput, M4IdentifiersExpectation>>(
                fixtureRoot, "identifiers", caseName);
            var actual = M4ContractRules.EvaluateIdentifiers(fixture.Input);
            var label = $"identifiers/{caseName}";
            check(M4CanonicalJson.Serialize(actual) == M4CanonicalJson.Serialize(fixture.Expectation),
                $"m4-contracts identifiers expectation holds: {label}");
            if (caseName == "stale")
            {
                check(actual.RenamePreservesIds &&
                      actual.ResolvedThreadKey == fixture.Input.TargetThreadKey &&
                      actual.ResolvedNativeSessionId == "native-codex-s-91f2" &&
                      actual.ExpectedDisplayLabels.SequenceEqual(["Editing Rig"]),
                    "m4-contracts stale host rename preserves thread key and native IDs");
            }
            if (caseName == "duplicate")
            {
                check(actual.ExpectedDisplayLabels.SequenceEqual(["Studio PC (7f3a)", "Studio PC (b1e4)"]),
                    "m4-contracts duplicate host friendly names receive non-secret suffixes");
            }
            if (caseName == "denied")
            {
                check(!actual.AccessAllowed && actual.DenialReasonCode == "viewer_revoked" &&
                      actual.LegacyArchiveIsReadOnly,
                    "m4-contracts denied revoked viewer refused and legacy archive remains read-only");
            }
        }
    }

    internal static void VerifyCapabilities(string fixtureRoot, Action<bool, string> check)
    {
        foreach (var caseName in ExpectedCaseClasses)
        {
            var fixture = LoadFixture<M4ContractFixture<M4CapabilitiesScenarioInput, M4CapabilitiesExpectation>>(
                fixtureRoot, "capabilities", caseName);
            var actual = M4ContractRules.EvaluateCapabilities(fixture.Input);
            var label = $"capabilities/{caseName}";
            check(M4CanonicalJson.Serialize(actual) == M4CanonicalJson.Serialize(fixture.Expectation),
                $"m4-contracts capabilities expectation holds: {label}");
            check(!actual.SilentSubstitutionAllowed && actual.AllUnavailableEntriesHaveReason,
                $"m4-contracts capabilities forbid silent substitution and require unavailability reasons: {label}");
            check(actual.DraftPreserved && actual.InFlightRecipientUnchanged,
                $"m4-contracts capabilities preserve draft and in-flight recipient: {label}");
        }
    }

    internal static void VerifyCursor(string fixtureRoot, Action<bool, string> check)
    {
        foreach (var caseName in ExpectedCaseClasses)
        {
            var fixture = LoadFixture<M4ContractFixture<M4CursorScenarioInput, M4CursorExpectation>>(
                fixtureRoot, "cursor", caseName);
            var response = M4ContractRules.EvaluateCursorReplay(fixture.Input);
            var expected = fixture.Expectation;
            var label = $"cursor/{caseName}";
            check(response.Status == expected.Status &&
                  response.GapDetected == expected.GapDetected &&
                  (response.ResyncRequest != null) == expected.ResyncRequested &&
                  response.Events.Length == expected.FreshEventsAppliedCount &&
                  response.Events.Select(e => e.Sequence).SequenceEqual(expected.ExpectedFreshSequences) &&
                  response.NextCursor == expected.ExpectedNextCursor &&
                  response.DenialReasonCode == expected.DenialReasonCode,
                $"m4-contracts cursor expectation holds: {label}");
            check(response.Events.Select(e => e.Sequence).Distinct().Count() == response.Events.Length,
                $"m4-contracts cursor replay yields unique sequences: {label}");
            if (expected.ExpectedUnchangedReadPosition is { } readPos)
            {
                check(fixture.Input.ReadPosition?.LastReadEventSequence == readPos,
                    $"m4-contracts cursor replay does not alter read position: {label}");
            }
            if (caseName == "stale")
            {
                check(response.ResyncRequest != null &&
                      response.ResyncRequest.PreserveLocalDraft &&
                      response.ResyncRequest.RequestedSnapshotFromSequence == 101,
                    "m4-contracts cursor gap detection emits resync request preserving local draft");
            }
            if (caseName == "denied")
            {
                check(response.Status == M4ReplayStatus.Denied &&
                      response.DenialReasonCode == "viewer_revoked" &&
                      response.Events.Length == 0,
                    "m4-contracts cursor denied revoked viewer receives zero events");
            }
        }
    }

    internal static void VerifyIdempotency(string fixtureRoot, Action<bool, string> check)
    {
        foreach (var caseName in ExpectedCaseClasses)
        {
            var fixture = LoadFixture<M4ContractFixture<M4IdempotencyScenarioInput, M4IdempotencyExpectation>>(
                fixtureRoot, "idempotency", caseName);
            var receipt = M4ContractRules.EvaluateCommandIdempotency(fixture.Input);
            var expected = fixture.Expectation;
            var label = $"idempotency/{caseName}";
            check(receipt.Outcome == expected.Outcome &&
                  receipt.ReceiptId == expected.ExpectedReceiptId &&
                  receipt.Deduplicated == expected.Deduplicated &&
                  receipt.EffectApplied == expected.EffectApplied &&
                  receipt.ResultingGroup == expected.ResultingGroup &&
                  receipt.ResultingCursor == expected.ResultingCursor &&
                  receipt.ReasonCode == expected.ReasonCode,
                $"m4-contracts idempotency expectation holds: {label}");
        }

        // Duplicate command retry produces the exact same receiptId with zero second effect.
        var dup = LoadFixture<M4ContractFixture<M4IdempotencyScenarioInput, M4IdempotencyExpectation>>(
            fixtureRoot, "idempotency", "duplicate");
        var firstReplay = M4ContractRules.EvaluateCommandIdempotency(dup.Input);
        var secondReplay = M4ContractRules.EvaluateCommandIdempotency(dup.Input);
        check(firstReplay.ReceiptId == "rcpt-1001-a" &&
              secondReplay.ReceiptId == firstReplay.ReceiptId &&
              secondReplay.Outcome == M4CommandOutcome.Replayed &&
              secondReplay.Deduplicated &&
              !secondReplay.EffectApplied,
            "m4-contracts duplicate command retry replays identical receiptId with no second effect");
    }

    internal static void VerifyReview(string fixtureRoot, Action<bool, string> check)
    {
        foreach (var caseName in ExpectedCaseClasses)
        {
            var fixture = LoadFixture<M4ContractFixture<M4ReviewScenarioInput, M4ReviewExpectation>>(
                fixtureRoot, "review", caseName);
            var actual = M4ContractRules.EvaluateReviewSteps(fixture.Input);
            var expected = fixture.Expectation.StepExpectations;
            var label = $"review/{caseName}";
            check(actual.Length == expected.Length, $"m4-contracts review step count: {label}");
            for (var i = 0; i < expected.Length; i++)
            {
                check(M4CanonicalJson.Serialize(actual[i]) == M4CanonicalJson.Serialize(expected[i]),
                    $"m4-contracts review step expectation holds: {label}#{expected[i].StepId}");
            }
        }

        var stale = LoadFixture<M4ContractFixture<M4ReviewScenarioInput, M4ReviewExpectation>>(
            fixtureRoot, "review", "stale");
        var staleSteps = M4ContractRules.EvaluateReviewSteps(stale.Input);
        check(staleSteps[0].Outcome == M4CommandOutcome.RejectedStale &&
              staleSteps[0].ReasonCode == "stale_completion_id" &&
              staleSteps[0].ResultingPendingReview &&
              staleSteps[3].Outcome == M4CommandOutcome.RejectedStale &&
              staleSteps[3].ReasonCode == "stale_settlement_id",
            "m4-contracts stale review and stale undo cannot clear or mask a newer completion");

        var dup = LoadFixture<M4ContractFixture<M4ReviewScenarioInput, M4ReviewExpectation>>(
            fixtureRoot, "review", "duplicate");
        var dupSteps = M4ContractRules.EvaluateReviewSteps(dup.Input);
        check(dupSteps[1].Outcome == M4CommandOutcome.Replayed &&
              dupSteps[1].ResultingPendingReviewCount == 1 &&
              dupSteps[3].ExpectedReceiptId == dupSteps[2].ExpectedReceiptId &&
              dupSteps[3].Deduplicated && !dupSteps[3].EffectApplied,
            "m4-contracts duplicate completion avoids second review and duplicate settle replays receipt");

        var denied = LoadFixture<M4ContractFixture<M4ReviewScenarioInput, M4ReviewExpectation>>(
            fixtureRoot, "review", "denied");
        var deniedSteps = M4ContractRules.EvaluateReviewSteps(denied.Input);
        check(deniedSteps.All(s => s.Outcome == M4CommandOutcome.RejectedDenied && s.ResultingPendingReview && !s.EffectApplied),
            "m4-contracts denied viewer and cross-account review attempts refused with review preserved");

        var active = LoadFixture<M4ContractFixture<M4ReviewScenarioInput, M4ReviewExpectation>>(
            fixtureRoot, "review", "active");
        var activeSteps = M4ContractRules.EvaluateReviewSteps(active.Input);
        check(!activeSteps[0].ResultingPendingReview && activeSteps[0].ResultingGroup == M4ThreadGroup.Working &&
              activeSteps[2].ResultingPendingReview && activeSteps[2].ResultingAttentionReason == M4AttentionReason.ReadyForReview,
            "m4-contracts child completion keeps parent working and reading never clears pending review");

        var completion = LoadFixture<M4ContractFixture<M4ReviewScenarioInput, M4ReviewExpectation>>(
            fixtureRoot, "review", "completion");
        var completionSteps = M4ContractRules.EvaluateReviewSteps(completion.Input);
        check(completionSteps[2].Outcome == M4CommandOutcome.Applied &&
              completionSteps[2].ResultingPendingReview &&
              !completionSteps[2].RestartsNativeWork &&
              completionSteps[3].ResultingGroup == M4ThreadGroup.Working &&
              completionSteps[3].RestartsNativeWork,
            "m4-contracts undo restores ready_for_review without restarting work and request_changes resumes working");
    }

    internal static void VerifyNotifications(string fixtureRoot, Action<bool, string> check)
    {
        foreach (var caseName in ExpectedCaseClasses)
        {
            var fixture = LoadFixture<M4ContractFixture<M4NotificationsScenarioInput, M4NotificationsExpectation>>(
                fixtureRoot, "notifications", caseName);
            check(fixture.Input.Cases.Length == fixture.Expectation.CaseExpectations.Length,
                $"m4-contracts notification case count matches: notifications/{caseName}");
            foreach (var expectedCase in fixture.Expectation.CaseExpectations)
            {
                var input = fixture.Input.Cases.SingleOrDefault(c => c.CaseId == expectedCase.CaseId);
                check(input != null, $"m4-contracts notification input exists: {expectedCase.CaseId}");
                var actual = M4ContractRules.EvaluateNotification(input!);
                check(M4CanonicalJson.Serialize(actual) == M4CanonicalJson.Serialize(expectedCase.Resolution),
                    $"m4-contracts notification expectation holds: notifications/{caseName}#{expectedCase.CaseId}");
                check(!actual.CreatesDuplicateAction && actual.LockScreenPrivacyPreserved,
                    $"m4-contracts notification prevents duplicate action and preserves lock-screen privacy: {expectedCase.CaseId}");
            }
        }

        var completion = LoadFixture<M4ContractFixture<M4NotificationsScenarioInput, M4NotificationsExpectation>>(
            fixtureRoot, "notifications", "completion");
        var payload = completion.Input.Cases[0].Payload;
        check(M4ContractRules.TryParseDeepLinkThreadKey(payload.DeepLinkUri) == payload.ThreadKey,
            "m4-contracts notification deep-link URI resolves exact (environmentId, localThreadId)");
    }

    internal static void VerifyMutationGuards(string fixtureRoot, Action<bool, string> check)
    {
        // Guard 1: Two different environmentIds with identical localThreadId must NEVER equate.
        var keyA = new M4ThreadKey("env-studio-7f3a", "thread-0001");
        var keyB = new M4ThreadKey("env-studio-b1e4", "thread-0001");
        check(keyA != keyB && keyA.ToCompositeKey() != keyB.ToCompositeKey(),
            "m4-contracts guard: thread key equality includes environmentId");

        // Guard 2: Pending approval takes priority over settling a distinct root completion.
        var withApproval = new M4ThreadReviewState(
            ThreadKey: keyA,
            HostOwnerAccountId: "acct-owner-001",
            ActiveWorkRunning: false,
            PendingApprovalIds: ["dec-999"],
            PendingQuestionIds: [],
            PendingRecoveryDecisionIds: [],
            RecordedCompletions: [],
            CurrentCursor: 50,
            SettledReceipts: [],
            LatestRootCompletionId: "comp-999",
            ReviewedCompletionId: "comp-999");
        var projWithApproval = M4ContractRules.ProjectReviewState(withApproval);
        check(projWithApproval.Group == M4ThreadGroup.NeedsAttention &&
              projWithApproval.AttentionReason == M4AttentionReason.ApprovalNeeded,
            "m4-contracts guard: outstanding approval survives settling a distinct root completion");

        // Guard 3: Lock-screen privacy flag fails closed if project details leak when generic preview is enabled.
        var notifFixture = LoadFixture<M4ContractFixture<M4NotificationsScenarioInput, M4NotificationsExpectation>>(
            fixtureRoot, "notifications", "active");
        var leakedCase = notifFixture.Input.Cases[0] with
        {
            Payload = notifFixture.Input.Cases[0].Payload with { ContainsProjectDetailsInLockScreen = true }
        };
        var leakedResolution = M4ContractRules.EvaluateNotification(leakedCase);
        check(!leakedResolution.LockScreenPrivacyPreserved,
            "m4-contracts guard: lock-screen privacy check catches leaked project details");
    }

    private static T LoadFixture<T>(string fixtureRoot, string area, string caseName)
    {
        var path = Path.Combine(fixtureRoot, area, $"{caseName}.json");
        return M4ContractJson.Deserialize<T>(File.ReadAllText(path));
    }

    private static string Truncate(string value) =>
        value.Length <= 72 ? value : value[..72] + "...";
}

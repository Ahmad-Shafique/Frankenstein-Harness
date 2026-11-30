param([Parameter(Mandatory)][string] $Evidence, [string] $MutationId)
$ErrorActionPreference = 'Stop'
$evidencePath = (Resolve-Path -LiteralPath $Evidence).ProviderPath
$root = Split-Path -Parent $PSScriptRoot
$archive = Join-Path $evidencePath 'policy-input.zip'
$dotnet = (Get-Command dotnet).Source
$sha = git -C $root rev-parse HEAD
if ($LASTEXITCODE) { throw 'Cannot identify source commit.' }
if (git -C $root status --porcelain) { throw 'Run policy mutations on a clean committed checkout.' }
git -C $root archive --format=zip "--output=$archive" $sha
if ($LASTEXITCODE) { throw 'Cannot archive source.' }

$mutations = @(
    @{ id = 'staffing-manual-ownership'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'staffing.Manual ? state.WorkerLimit : staffing.Recommendation?.Workers ?? 2';
       new = 'staffing.Recommendation?.Workers ?? 2';
       expected = 'manual ownership drains workers and wins over revised forecasts and replay' },
    @{ id = 'staffing-exact-deadline'; path = 'src/Core/StaffingForecast.cs';
       old = 'duration => duration <= timeRemaining.Value';
       new = 'duration => duration < timeRemaining.Value';
       expected = 'four independent chains meet 7 days with the lowest forecast of 4 workers in 7 days' },
    @{ id = 'worker-slot-boundary'; path = 'src/Core/WorkQueue.cs';
       old = 'if (active.Count >= limit) return null;';
       new = 'if (active.Count >= limit && limit != 20) return null;';
       expected = 'atomic admission at 20' },
    @{ id = 'approval-action-binding'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (index < 0) return new("No matching approval.", run);';
       new = 'if (index < 0 && actions.Length > 0) index = 0; if (index < 0) return new("No matching approval.", run);';
       expected = 'unmatched approval leaves every action pending' },
    @{ id = 'extension-tool-disabled-staging'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (record is not { Enabled: true } || record.Manifest.Version != binding.ExtensionVersion)';
       new = 'if (record == null || record.Manifest.Version != binding.ExtensionVersion)';
       expected = 'a disabled extension is rejected by both runtime resolution and the durable journal boundary';
       suite = 'extension-tools' },
    @{ id = 'unapproved-action-settlement'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (action.Approval is ApprovalDecision.Pending or ApprovalDecision.Denied)';
       new = 'if (action.Approval == ApprovalDecision.Pending)';
       expected = 'Expected Tool action was not approved.' },
    @{ id = 'stale-lease'; path = 'src/Core/WorkQueue.cs';
       regex = '(?s)(public bool Release\(WorkLease lease, bool integrated\)\s*\{\s*lock \(gate\)\s*\{\s*var key = [^;]+;\s*)if \(!active\.TryGetValue\(key, out var current\) \|\| current != lease\) return false;';
       replacement = '$1if (!active.TryGetValue(key, out var current)) return false;';
       expected = 'old lease cannot record integration' },
    @{ id = 'token-reservation'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'SummarizeBudget()!.Remaining < reserve'; new = 'SummarizeBudget()!.Remaining < 0';
       expected = 'concurrent workers cannot double-reserve budget' },
    @{ id = 'stale-tool-settlement'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (action.Generation != state.Bindings?.GetValueOrDefault(action.BindingTarget ?? action.Target)?.Generation)';
       new = 'if (action.Generation < 0)'; expected = 'Expected Stale tool action.' },
    @{ id = 'stale-read-guard'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (readSha256 != null && workspacePath != null && !MatchesFileSha256(workspacePath, readSha256))';
       new = 'if (readSha256 == "never" && workspacePath != null && !MatchesFileSha256(workspacePath, readSha256))';
       expected = 'an external edit between the model read and the write is refused until the file is read again' },
    @{ id = 'undo-apply-gate'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (!apply || preview.Status != "Restorable") return new(preview.Message, run);';
       new = 'if (!apply || preview.Status == "Never") return new(preview.Message, run);';
       expected = 'an already-restored file is refused without another reversal' },
    @{ id = 'undo-outside-effects'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (item.Number <= settledAt || item.Kind != "Direction recorded" || item.Target != target) continue;';
       new = 'if (item.Number <= settledAt || item.Kind == "Direction recorded" || item.Target != target) continue;';
       expected = 'the undo preview identifies the later same-file write and the task direction as outside the restore' },
    @{ id = 'comment-delivery'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'recorded.Add(comment with { DeliveredEvent = delivered.Events.Length });';
       new = 'recorded.Add(comment);';
       expected = 'a plan comment is durably delivered once and replays its receipt';
       suite = 'comments' },
    @{ id = 'comment-fanout'; path = 'src/Infrastructure/FixtureJournal.cs';
       regex = '(foreach \(var anchor in anchors\)\s*\{)';
       replacement = '$1 if (anchor != anchors[0]) continue;';
       expected = 'an instruction fans out to every recipient task once';
       suite = 'comments' },
    @{ id = 'removed-anchor-visibility'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'return state.Plan.Any(task => $"task:{task.Id}" == item.Anchor) ? null : state.PlanRevision;';
       new = 'return null;';
       expected = 'a removed anchor stays visible while an unambiguous anchor carries forward';
       suite = 'comments' },
    @{ id = 'permission-ceiling'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (ceiling is { Decision: PermissionDecision.Block } && decision != PermissionDecision.Block)';
       new = 'if (false && ceiling is { Decision: PermissionDecision.Block } && decision != PermissionDecision.Block)';
       expected = 'a task rule cannot exceed the run authority ceiling';
       suite = 'permissions' },
    @{ id = 'action-input-fence'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (actions.Any(action => action.AttemptId == attempt.Id && action.Operation == operation))';
       new = 'if (false && actions.Any(action => action.AttemptId == attempt.Id && action.Operation == operation))';
       expected = 'the approved grant does not extend to changed inputs on the same attempt';
       suite = 'permissions' },
    @{ id = 'permission-coverage-gate'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'else if (state.PermissionCoverageRequired)';
       new = 'else if (false && state.PermissionCoverageRequired)';
       expected = 'an uncovered operation stops dispatch while permission coverage is required';
       suite = 'permissions' },
    @{ id = 'reconnection-hold'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if ((state.ProviderHolds ?? []).TryGetValue(target, out var heldConnection))';
       new = 'if (false && (state.ProviderHolds ?? []).TryGetValue(target, out var heldConnection))';
       expected = 'the disconnected provider''s target waits for reconnection';
       suite = 'provider-reconnection' },
    @{ id = 'cache-warming-opt-in'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = '(state.CacheWarmingOptIn ?? []).TryGetValue(providerId, out var enabled) && enabled;';
       new = 'false && (state.CacheWarmingOptIn ?? []).TryGetValue(providerId, out var enabled) && enabled;';
       expected = 'an opted-in provider enables cache warming';
       suite = 'cache-warming' },
    @{ id = 'artifact-preservation'; path = 'src/Coordinator/TrackedModelTurns.cs';
       old = 'var artifact = journal.SaveArtifact("compacted-input", handoffInput, "full input preserved when the handoff exceeded the model context window");';
       new = 'var artifact = journal.SaveArtifact("compacted-input", "", "saved empty instead of the complete input");';
       expected = 'a compacted handoff keeps the complete input as one referenced artifact and sends only the excerpt plus its reference';
       suite = 'artifacts' },
    @{ id = 'cache-unknown-display'; path = 'src/Core/RequestUsage.cs';
       old = 'CacheHitsIncludedInInput?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"';
       new = 'CacheHitsIncludedInInput?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unavailable"';
       expected = 'a provider with unknown cache metadata displays unknown';
       suite = 'artifacts' },
    @{ id = 'resolved-tool-unblock'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = '(action.Approval == ApprovalDecision.Allowed && !ResolvedToolOutcome(action))';
       new = '(action.Approval == ApprovalDecision.Allowed)';
       expected = 'an approved tool intent dispatches once, records its result durably, and unblocks the binding target';
       suite = 'extension-tools' },
    @{ id = 'verdict-coverage'; path = 'src/Core/GoalReview.cs';
       old = 'if (verdict == "complete" && covered.Length < criteria.Length)';
       new = 'if (verdict == "complete" && covered.Length < 0)';
       expected = 'a complete verdict without criterion evidence is refused and reopens its task';
       suite = 'goal-review' },
    @{ id = 'workflow-budget-replay'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'TokenBudget = definition.Budget,';
       new = 'TokenBudget = state.TokenBudget,';
       expected = 'starting a workflow begins a fresh run with its plan and its own budget';
       suite = 'workflows' },
    @{ id = 'schedule-once-guard'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (schedule.Status != "scheduled" || schedule.DueAt > now) continue;';
       new = 'if (schedule.DueAt > now) continue;';
       expected = 'a workflow on a credentialed provider fires once the previous run finishes';
       suite = 'workflows' },
    @{ id = 'proposal-review-gate'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (proposals[index].Status != "pending")';
       new = 'if (false && proposals[index].Status != "pending")';
       expected = 'a removed proposal cannot become an instruction';
       suite = 'proposals' },
    @{ id = 'search-provenance'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'matches.Add($"event {item.Number} at {item.RecordedAt:HH:mm:ss} ({item.Kind}): {item.Text}" +';
       new = 'matches.Add(item.Text +';
       expected = 'search finds earlier review findings with their provenance';
       suite = 'session-search' },
    @{ id = 'isolation-hold'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (IsolationHoldReason(target) is { } hold)';
       new = 'if (false && IsolationHoldReason(target) is { } hold)';
       expected = 'a required-isolation task is held with a stated reason before any backend is discovered';
       suite = 'isolation' },
    @{ id = 'sandbox-network-boundary'; path = 'src/Infrastructure/DockerSandboxBackend.cs';
       old = '"--network", "none"'; new = '"--network", "bridge"';
       expected = 'the Docker command grants only the task worktree, disables network, drops capabilities, and cleans up';
       suite = 'sandbox-policy' },
    @{ id = 'sandbox-workspace-boundary'; path = 'src/Infrastructure/DockerSandboxBackend.cs';
       old = '$"type=bind,source={workspace},target=/workspace"';
       new = '$"type=bind,source={Path.GetPathRoot(workspace)},target=/workspace"';
       expected = 'the Docker command grants only the task worktree, disables network, drops capabilities, and cleans up';
       suite = 'sandbox-policy' },
    @{ id = 'sandbox-create-cancellation-cleanup'; path = 'src/Infrastructure/DockerSandboxBackend.cs';
       old = 'if (createAttempted)'; new = 'if (false && createAttempted)';
       expected = 'cancellation removes the container so its process tree cannot outlive the task';
       suite = 'sandbox-policy' },
    @{ id = 'sandbox-credential-boundary'; path = 'src/Infrastructure/DockerSandboxBackend.cs';
       old = 'if (request.CredentialTargets is { Length: > 0 })';
       new = 'if (false && request.CredentialTargets is { Length: > 0 })';
       expected = 'a task cannot pass host credentials into the Docker backend';
       suite = 'sandbox-policy' },
    @{ id = 'sandbox-disappearance-hold'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'run = Append(run, "Task held", reason, target);';
       new = 'if (backend.Available) run = Append(run, "Task held", reason, target);';
       expected = 'backend loss durably holds the required task with its missing prerequisite';
       suite = 'sandbox-policy' },
    @{ id = 'publication-gate'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (state.GoalReviewRequired && !(state.Verdicts ?? []).Any(item =>';
       new = 'if (false && state.GoalReviewRequired && !(state.Verdicts ?? []).Any(item =>';
       expected = 'final publication is refused before an accepted judge verdict';
       suite = 'goal-judge' },
    @{ id = 'judge-budget-admission'; path = 'src/Coordinator/TrackedModelTurns.cs';
       old = 'return bounds == null ? null : required;';
       new = 'return null;';
       expected = 'a judge call is refused like any attempt when the run budget is exhausted';
       suite = 'goal-judge' },
    @{ id = 'judge-recovery-reconciliation'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (!providersConfigured && attempt.BindingTarget != "judge") continue;';
       new = 'if (!providersConfigured && attempt.BindingTarget != "reconciliation-role") continue;';
       expected = 'recovery reconciles the uncertain judge dispatch without retry';
       suite = 'goal-judge' },
    @{ id = 'tool-result-delivery'; path = 'src/Coordinator/TrackedModelTurns.cs';
       old = 'input = BuildToolResultTranscript(pendingResults) + "\n\n" + input;';
       new = 'input = string.Concat(string.Empty, input);';
       expected = 'the next turn for the binding target carries the resolved tool results to the model';
       suite = 'tool-results' },
    @{ id = 'stale-reference-guard'; path = 'src/Infrastructure/FixtureJournal.cs';
       regex = '(?s)(public AssistanceSession ValidateAssistanceInput\(Guid sessionId, string reference\)\s*\{\s*lock \(gate\)\s*\{\s*var \(session, _\) = ActiveAssistanceSession\(sessionId\);\s*EnsureAssistanceControl\(session\);\s*)if \(!session\.KnownReferences\.Contains\(reference, StringComparer\.Ordinal\)\)';
       replacement = '$1if (false && !session.KnownReferences.Contains(reference, StringComparer.Ordinal))';
       expected = 'a stale selection is refused during preflight before adapter input';
       suite = 'assistance' },
    @{ id = 'assistance-owner-gate'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (session.Owner == "user")';
       new = 'if (false && session.Owner == "user")';
       expected = 'user takeover refuses the next adapter input before it is dispatched';
       suite = 'assistance' },
    @{ id = 'assistance-screen-lock-gate'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (session.Owner == "screen-lock")';
       new = 'if (false && session.Owner == "screen-lock")';
       expected = 'screen lock pauses the session and refuses input before dispatch';
       suite = 'assistance' },
    @{ id = 'assistance-transfer-scope'; path = 'src/Coordinator/AssistanceScopePolicy.cs';
       old = 'if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))';
       new = 'if (false && !candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))';
       expected = 'an out-of-scope transfer path is refused';
       suite = 'assistance-runtime' },
    @{ id = 'assistance-send-scope'; path = 'src/Coordinator/AssistanceScopePolicy.cs';
       old = 'if (!allowedOrigins.Contains(uri.GetLeftPart(UriPartial.Authority), StringComparer.OrdinalIgnoreCase))';
       new = 'if (false && !allowedOrigins.Contains(uri.GetLeftPart(UriPartial.Authority), StringComparer.OrdinalIgnoreCase))';
       expected = 'a send to an origin outside the explicit scope is refused';
       suite = 'assistance-runtime' },
    @{ id = 'client-token-guard'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (session.Revoked) throw new InvalidOperationException("This device''s access was revoked.");';
       new = 'if (false && session.Revoked) throw new InvalidOperationException("This device''s access was revoked.");';
       expected = 'a revoked device loses command and event access';
       suite = 'clients' },
    @{ id = 'background-completion-once'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (job.Status == "completed")';
       new = 'if (false && job.Status == "completed")';
       expected = 'a background job emits its completion once';
       suite = 'tool-catalog' },
    @{ id = 'telemetry-opt-in-gate'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (!state.TelemetryOptIn)';
       new = 'if (false && !state.TelemetryOptIn)';
       expected = 'telemetry export without opt-in is refused';
       suite = 'telemetry' },
    @{ id = 'tool-script-approval-gate'; path = 'src/Infrastructure/ExtensionRuntime.cs';
       old = 'if (action.Approval == ApprovalDecision.Pending) return action;';
       new = 'if (action.Approval != ApprovalDecision.Pending) return action;';
       expected = 'a pending script step pauses the script for the same explicit approval without dispatching';
       suite = 'tool-scripts' },
    @{ id = 'tool-script-terminal-once'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'scripts[index] = script with { Status = status, FinishedAt = DateTimeOffset.UtcNow, Detail = detail };';
       new = 'scripts[index] = script with { Status = "running", FinishedAt = DateTimeOffset.UtcNow, Detail = detail };';
       expected = 'a denied script step stops the script without dispatching and its refusal records once';
       suite = 'tool-scripts' },
    @{ id = 'doctor-hold-gate'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'else holds.Add(task.Id);';
       new = 'else runnable.Add(task.Id);';
       expected = 'admission stays independent: only the failed prerequisite holds its own task';
       suite = 'doctor' },
    @{ id = 'session-stale-run-fence'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (command.ExpectedRunId is { } expectedRunId && expectedRunId != run?.Id)';
       new = 'if (false && command.ExpectedRunId is { } expectedRunId && expectedRunId != run?.Id)';
       expected = 'archived history is read-only and refuses directions and model switches';
       suite = 'sessions' },
    @{ id = 'session-replay-per-run'; path = 'src/Core/SessionProtocol.cs';
       old = 'if (!appliedNumbers.TryGetValue(page.RunId, out var seen))';
       new = 'if (!appliedNumbers.TryGetValue(Guid.Empty, out var seen))';
       expected = 'reconnecting to an archived run replays zero duplicate events without new calls or actions';
       suite = 'sessions' },
    @{ id = 'explain-historical-provenance'; path = 'src/Core/DecisionExplanationProtocol.cs';
       old = 'var deadline = record.RecordedDeadline is { } d ? d.UtcDateTime.ToString("u") : Unknown;';
       new = 'var deadline = Unknown;';
       expected = 'explanations capture deadline, manual override, skill/policy revision, fallback binding, and resulting action';
       suite = 'explain' },
    @{ id = 'owned-process-cleanup-guard'; path = 'src/Core/DesktopActivityProtocol.cs';
       old = 'return Math.Abs((expected.StartedAtUtc - actualStartedAtUtc).TotalMilliseconds) <= 500;';
       new = 'return true;';
       expected = 'cleanup refuses user-owned processes and mismatched creation times';
       suite = 'assistance-runtime' },
    @{ id = 'compare-denominator-includes-failures'; path = 'src/Core/ModelComparisonProtocol.cs';
       old = 'var denominator = Math.Max(1, sampleSize);';
       new = 'var denominator = Math.Max(1, accepted);';
       expected = 'controlled comparison isolates worktrees, caps total spend, includes failures in denominator, and marks unknown prices';
       suite = 'workflows' },
    @{ id = 'supervisor-stale-generation-fence'; path = 'src/Core/SupervisorProtocol.cs';
       old = 'if (current.Generation != generation)';
       new = 'if (false && current.Generation != generation)';
       expected = 'late publication by a replaced stale worker generation is refused';
       suite = 'supervisor-s02' },
    @{ id = 'supervisor-budget-cap-gate'; path = 'src/Core/SupervisorProtocol.cs';
       old = 'if (state.SpentTokens + ReservedTotal() + reservePerTask > state.TokenBudgetCap)';
       new = 'if (false && state.SpentTokens + ReservedTotal() + reservePerTask > state.TokenBudgetCap)';
       expected = 'token budget cap prevents over-budget worker admission';
       suite = 'supervisor-s03' },
    @{ id = 'supervisor-closure-pause-order'; path = 'src/Core/SupervisorProtocol.cs';
       old = 'var ordered = new[] { ("strategist", state.StrategistJobId), ("launcher", state.LauncherJobId) };';
       new = 'var ordered = new[] { ("launcher", state.LauncherJobId), ("strategist", state.StrategistJobId) };';
       expected = 'closure persists closing receipt before touching schedules and pauses strategist first';
       suite = 'supervisor-s04' },
    @{ id = 'changes-diff-bound'; path = 'src/Infrastructure/WorktreeChanges.cs';
       old = 'if (bytes > GitChangesLimits.MaxDiffBytes)';
       new = 'if (bytes < 0)';
       expected = 'an oversized diff is abbreviated with an explicit note and still shows the early edits';
       suite = 'git-changes' },
    @{ id = 'handoff-hash-verify'; path = 'src/Infrastructure/RunHandoff.cs';
       old = 'if (file.Bytes != content.Length || file.Sha256 != actualSha) damage.Add($"modified: {file.Path}");';
       new = 'if (file.Bytes == content.Length && file.Sha256 == actualSha) damage.Add($"modified: {file.Path}");';
       expected = 'the fresh bundle verifies its own hashes and reports integration as unknown when none is recorded';
       suite = 'handoff' },
    @{ id = 'usage-replay'; path = 'src/Infrastructure/FixtureJournal.cs';
       old = 'if (next == attempts[index]) return;';
       new = 'if (next == attempts[index]) { Save(state with { Attempts = [.. attempts, next] }); return; }';
       expected = 'streamed final usage event replay survives reopen without increasing token totals' },
    @{ id = 'included-cache-tokens'; path = 'src/Core/RequestUsage.cs';
       old = 'Sum(attempts.Select(record => record.Tokens?.Input))';
       new = 'Sum(attempts.Select(record => record.Tokens?.Input + (record.Tokens?.CacheHitsIncludedInInput ?? 0)))';
       expected = 'streamed final usage event replay survives reopen without increasing token totals' },
    @{ id = 'included-reasoning-tokens'; path = 'src/Core/RequestUsage.cs';
       old = 'Sum(attempts.Select(record => record.Tokens?.Output))';
       new = 'Sum(attempts.Select(record => record.Tokens?.Output + (record.Tokens?.ReasoningIncludedInOutput ?? 0)))';
       expected = 'streamed final usage event replay survives reopen without increasing token totals' }
)
$selectedMutations = @($mutations)
if ($MutationId) {
    $selectedMutations = @($mutations | Where-Object { $_.id -eq $MutationId })
    if ($selectedMutations.Count -ne 1) { throw "Unknown policy mutation: $MutationId." }
}
$results = @()
$report = Join-Path $evidencePath 'policy-mutations.json'
foreach ($case in @(@{ id = 'baseline' }) + $selectedMutations) {
    $directory = New-Item -ItemType Directory -Path (Join-Path $evidencePath $case.id)
    $source = Join-Path $directory.FullName 'source'
    Expand-Archive -LiteralPath $archive -DestinationPath $source
    if ($case.path) {
        $file = Join-Path $source $case.path
        $content = [IO.File]::ReadAllText($file)
        $anchorCount = if ($case.regex) {
            [regex]::Matches($content, $case.regex).Count
        } else {
            [regex]::Matches($content, [regex]::Escape($case.old)).Count
        }
        if ($anchorCount -ne 1) {
            throw "Mutation anchor for $($case.id) must match exactly once."
        }
        if ($case.regex) { $content = [regex]::Replace($content, $case.regex, $case.replacement) }
        else { $content = $content.Replace($case.old, $case.new) }
        [IO.File]::WriteAllText($file, $content)
    }
    Push-Location $source
    try {
        & $dotnet restore tests/ContractTests --locked-mode -m:1 | Out-Host
        if ($LASTEXITCODE) { throw "Restore failed for $($case.id)." }
        & $dotnet build tests/ContractTests --no-restore -m:1 -p:UseSharedCompilation=false | Out-Host
        if ($LASTEXITCODE) { throw "Build failed for $($case.id). A compiler error cannot kill a mutant." }
        $stdout = Join-Path $directory.FullName 'stdout.log'
        $stderr = Join-Path $directory.FullName 'stderr.log'
        $dll = Join-Path $source 'tests/ContractTests/bin/Debug/net9.0/ContractTests.dll'
        $journal = Join-Path $directory.FullName 'journal'
        $arguments = if ($case.suite -eq 'extension-tools') {
            @('"' + $dll + '"','--extension-tools', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'comments') {
            @('"' + $dll + '"','--comments', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'permissions') {
            @('"' + $dll + '"','--permissions', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'artifacts') {
            @('"' + $dll + '"','--artifacts', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'goal-review') {
            @('"' + $dll + '"','--goal-review', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'workflows') {
            @('"' + $dll + '"','--workflows', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'session-search') {
            @('"' + $dll + '"','--session-search', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'isolation') {
            @('"' + $dll + '"','--isolation', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'sandbox-policy') {
            @('"' + $dll + '"','--sandbox-policy', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'goal-judge') {
            @('"' + $dll + '"','--goal-judge', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'tool-results') {
            @('"' + $dll + '"','--tool-results', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'assistance') {
            @('"' + $dll + '"','--assistance', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'assistance-runtime') {
            @('"' + $dll + '"','--assistance-runtime', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'clients') {
            @('"' + $dll + '"','--clients', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'tool-catalog') {
            @('"' + $dll + '"','--tool-catalog', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'telemetry') {
            @('"' + $dll + '"','--telemetry', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'tool-scripts') {
            @('"' + $dll + '"','--tool-scripts', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'provider-reconnection') {
            @('"' + $dll + '"','--provider-reconnection', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'cache-warming') {
            @('"' + $dll + '"','--cache-warming', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'proposals') {
            @('"' + $dll + '"','--proposals', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'handoff') {
            @('"' + $dll + '"','--handoff', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'git-changes') {
            @('"' + $dll + '"','--git-changes', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'doctor') {
            @('"' + $dll + '"','--doctor', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'sessions') {
            @('"' + $dll + '"','--sessions', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'explain') {
            @('"' + $dll + '"','--explain', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'supervisor-s02') {
            @('"' + $dll + '"','--supervisor-s02', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'supervisor-s03') {
            @('"' + $dll + '"','--supervisor-s03', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } elseif ($case.suite -eq 'supervisor-s04') {
            @('"' + $dll + '"','--supervisor-s04', '"' + (Join-Path $directory.FullName 'fixture') + '"')
        } else {
            @('"' + $dll + '"','--critical-policy', '"' + $journal + '"')
        }
        $process = Start-Process $dotnet -ArgumentList $arguments `
            -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru -WindowStyle Hidden
        try {
            # Windows PowerShell needs the retained handle to read a redirected process's exit code.
            $null = $process.Handle
            if (!$process.WaitForExit(30000)) {
                Stop-Process -Id $process.Id
                throw "Policy test timed out for $($case.id)."
            }
            $code = $process.ExitCode
        } finally { $process.Dispose() }
        $expectedFailure = $case.expected -and $code -ne 0 -and
            (Select-String -LiteralPath $stderr -SimpleMatch $case.expected -Quiet)
        $status = if ($case.id -eq 'baseline' -and $code -eq 0) { 'passed' }
            elseif ($expectedFailure) { 'killed' }
            elseif ($code -eq 0) { 'survived' }
            else { 'unexpected failure' }
        $results += [ordered]@{ mutant = $case.id; status = $status; exitCode = $code;
            expected = $case.expected; stdout = "$($case.id)/stdout.log"; stderr = "$($case.id)/stderr.log" }
        [ordered]@{ source = $sha; results = $results } | ConvertTo-Json -Depth 6 | Set-Content $report
        if ($status -notin 'passed','killed') { throw "Policy case $($case.id) ended as $status." }
        Write-Output "PASS $($case.id) $status"
    } finally { Pop-Location }
}

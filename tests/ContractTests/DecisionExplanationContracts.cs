using System.Security.Cryptography;
using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class DecisionExplanationContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        // 1. Create a run with a staffing decision (deadline + manual override), a skill-driven plan change,
        //    and a model fallback decision.
        var journalDir = Path.Combine(directory, "journal");
        var journal = new FixtureJournal(journalDir, coding: true);
        var limited = new ModelRoute("limited", "small-v1");
        var capable = new ModelRoute("capable", "pro-v2");
        journal.SetCatalog([limited, capable]);
        journal.StartCoding();
        var runId = journal.Snapshot()!.Id;

        // Staffing decision: deadline + manual worker limit override
        var deadlineReply = journal.Execute(new(Guid.NewGuid(), "/deadline 2027-06-15"));
        var originalDeadline = deadlineReply.Run!.Staffing!.Deadline!.Value;
        journal.Execute(new(Guid.NewGuid(), "/workers 6"));

        // Skill-driven plan change: load Markdown skill + user instructions + accept plan
        const string originalSkillName = "StrictCsvSkill.md";
        const string originalSkillMarkdown = "Keep CSV columns strictly quoted and decompose into parallel tasks.";
        var skillReply = journal.Execute(new(Guid.NewGuid(), "", LoadPlanningSkill: new(runId, originalSkillName, originalSkillMarkdown)));
        var originalSkillHash = skillReply.Run!.Policy!.Skill!.Sha256;
        var instrReply = journal.Execute(new(Guid.NewGuid(), "/planning instructions Prefer small verifiable slices."));
        var basis = instrReply.Run!;
        var accepted = journal.TryAcceptPlan(basis,
            [new PlannedTask("export", "Export CSV", [], "CSV matches schema.", EstimatedMinutes: 30)],
            [], "req-plan-1");
        check(accepted, "skill-driven plan accepted under recorded policy revision");

        // Model fallback decision: limited lacks 'structured_json', falls back to capable
        var limitedConn = new ScriptedConnection(limited.ConnectionId, limited.ModelId, _ => "limited",
            contextWindow: 4096, maxOutputTokens: 256, capabilities: ["text"]);
        var capableConn = new ScriptedConnection(capable.ConnectionId, capable.ModelId, _ => "capable-ok",
            contextWindow: 8192, maxOutputTokens: 256, capabilities: ["text", "structured_json"]);
        var catalog = new ModelCatalog();
        await catalog.RefreshAsync(limitedConn);
        await catalog.RefreshAsync(capableConn);
        var router = new ModelRouter(catalog, [limitedConn, capableConn]);
        var turns = new TrackedModelTurns(router, journal, new ProviderRunBounds(20_000, 256));
        var (actualRoute, _) = await turns.TurnAsync(limited, "generate export", "worker", "export",
            requiredCapabilities: ["structured_json"], configuredFallback: capable);
        check(actualRoute == capable, "model fallback routes the turn from limited to capable");

        // Capture initial explanations
        var initialAll = journal.Execute(new(Guid.NewGuid(), "/explain"));
        var staffingBefore = journal.ExplainDecisions("staffing").Last();
        var skillBefore = journal.ExplainDecisions("skill").Last();
        var fallbackBefore = journal.ExplainDecisions("fallback").Single();
        check(initialAll.Explanations is { Length: >= 4 } &&
              staffingBefore.OverrideDisplay.Contains("manual user override (limit 6)", StringComparison.Ordinal) &&
              staffingBefore.DeadlineDisplay.Contains(originalDeadline.UtcDateTime.ToString("yyyy-MM-dd"), StringComparison.Ordinal) &&
              skillBefore.PolicyOrSkillDisplay.Contains(originalSkillName, StringComparison.Ordinal) &&
              skillBefore.PolicyOrSkillDisplay.Contains(originalSkillHash[..12], StringComparison.Ordinal) &&
              skillBefore.PolicyOrSkillDisplay.Contains("plan r1", StringComparison.Ordinal) &&
              fallbackBefore.BindingDisplay.Contains("limited/small-v1 -> capable/pro-v2", StringComparison.Ordinal) &&
              fallbackBefore.BindingDisplay.Contains("structured_json", StringComparison.Ordinal),
            "explanations capture deadline, manual override, skill/policy revision, fallback binding, and resulting action");

        // 2. Change settings (new deadline, auto workers, unload skill, change instructions) and reopen from disk!
        journal.Execute(new(Guid.NewGuid(), "/deadline none"));
        journal.Execute(new(Guid.NewGuid(), "/workers auto"));
        journal.Execute(new(Guid.NewGuid(), "/planning unload"));
        journal.Execute(new(Guid.NewGuid(), "/planning instructions Completely different later instructions."));

        var journalFile = Path.Combine(journalDir, "fixture.json");
        var hashBefore = FileSha256(journalFile);
        var reopened = new FixtureJournal(journalDir, coding: true);

        // Re-query the ORIGINAL turns by sequence number after setting changes + restart!
        var staffingAfter = reopened.Execute(new(Guid.NewGuid(), $"/explain {staffingBefore.Sequence}")).Explanations!.Single();
        var skillAfter = reopened.Execute(new(Guid.NewGuid(), $"/explain {skillBefore.Sequence}")).Explanations!.Single();
        var fallbackAfter = reopened.Execute(new(Guid.NewGuid(), $"/explain {fallbackBefore.Sequence}")).Explanations!.Single();
        var hashAfter = FileSha256(journalFile);

        check(staffingAfter == staffingBefore &&
              staffingAfter.DeadlineDisplay.Contains(originalDeadline.UtcDateTime.ToString("yyyy-MM-dd"), StringComparison.Ordinal) &&
              staffingAfter.OverrideDisplay.Contains("manual user override (limit 6)", StringComparison.Ordinal),
            "after settings change and restart, original staffing explanation still cites its original deadline and override");

        check(skillAfter == skillBefore &&
              skillAfter.PolicyOrSkillDisplay.Contains(originalSkillName, StringComparison.Ordinal) &&
              skillAfter.PolicyOrSkillDisplay.Contains(originalSkillHash[..12], StringComparison.Ordinal) &&
              !skillAfter.PolicyOrSkillDisplay.Contains("Completely different later instructions", StringComparison.Ordinal),
            "after skill unload and restart, original skill-plan explanation still cites its original skill and policy revision");

        check(fallbackAfter == fallbackBefore &&
              fallbackAfter.BindingDisplay.Contains("limited/small-v1 -> capable/pro-v2", StringComparison.Ordinal) &&
              hashBefore == hashAfter,
            "after restart, original fallback explanation matches its original inputs and /explain writes zero bytes");

        // 3. Legacy journal with no DecisionRecord entries marks missing provenance fields explicitly as "unknown".
        var legacyDir = Path.Combine(directory, "legacy");
        Directory.CreateDirectory(legacyDir);
        var legacyRunId = Guid.NewGuid();
        var legacyJson = JsonSerializer.Serialize(new
        {
            Run = new
            {
                Id = legacyRunId,
                Goal = "Legacy fallback run",
                Steps = 5,
                Events = new object[]
                {
                    new { Number = 1, Kind = "Goal", Text = "Legacy fallback run" },
                    new { Number = 2, Kind = "Model fallback applied", Text = "old/a -> old/b (tools)", Target = "task:export" }
                },
                Lifecycle = 0
            },
            Receipts = new Dictionary<string, object>()
        });
        File.WriteAllText(Path.Combine(legacyDir, "fixture.json"), legacyJson);
        var legacyJournal = new FixtureJournal(legacyDir, coding: false);
        var legacyExplain = legacyJournal.Execute(new(Guid.NewGuid(), "/explain fallback"));
        var legacyItem = legacyExplain.Explanations!.Single();
        check(legacyItem.LegacyProvenanceMissing &&
              legacyItem.DeadlineDisplay == "unknown" &&
              legacyItem.OverrideDisplay == "unknown" &&
              legacyItem.Precedence == "unknown" &&
              legacyExplain.Message.Contains("missing fields marked unknown", StringComparison.Ordinal),
            "legacy turns without recorded provenance mark missing fields explicitly as unknown");
    }

    private static string FileSha256(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}

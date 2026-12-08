using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Harness.Core;
using Harness.Infrastructure;

internal static class ClientContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var editor = journal.RegisterClient("editor");
        var mobile = journal.RegisterClient("paired-mobile");
        check(editor.Token != mobile.Token && editor.Token.Length == 32 && !editor.Revoked,
            "registered devices receive distinct tokens");
        var fixtureJson = File.ReadAllText(Path.Combine(directory, "fixture.json"));
        var editorHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(editor.Token)));
        check(!fixtureJson.Contains(editor.Token, StringComparison.Ordinal) && fixtureJson.Contains(editorHash, StringComparison.Ordinal) &&
              fixtureJson.Contains("TokenHash", StringComparison.Ordinal),
            "fixture.json persists client token hashes and never the registered bearer token");

        journal.RecordCodingEvent("direction recorded while the client is connected", target: "task:export");
        var firstPage = journal.ClientEvents(editor.Token, 0);
        check(firstPage.Events.Length > 0 && firstPage.Cursor == journal.Snapshot()!.Events.Length,
            "a client replays events from cursor zero and saves the new cursor");
        var savedCursor = firstPage.Cursor;

        journal.RecordCodingEvent("second checkpoint while the editor is disconnected", target: "task:export");
        journal.RecordCodingEvent("third checkpoint after another interval", target: "task:import");
        var reconnected = journal.ClientEvents(editor.Token, savedCursor);
        check(reconnected.Events.Length == 2 &&
            reconnected.Events[0].Text.Contains("disconnected", StringComparison.Ordinal) &&
            reconnected.Cursor == journal.Snapshot()!.Events.Length,
            "reconnecting by run replays exactly the events missed since the saved cursor");

        var steerCommand = new Command(Guid.NewGuid(), "/steer task:export Keep the column order.");
        var steered = journal.ExecuteForClient(editor.Token, steerCommand);
        check(steered.Message.Contains("Direction recorded", StringComparison.Ordinal),
            "a client steers the run through the versioned command surface");

        var model = new ModelRoute("fixture", "model");
        journal.SetCatalog([model]);
        var attempt = journal.BeginBoundAttempt(model, "worker", "edit");
        journal.MarkInvoked(attempt.Id);
        journal.FinishAttempt(attempt.Id, AttemptOutcome.Succeeded, new("fixture", "proposal", null));
        var expectedHash = new string('D', 64);
        var action = journal.BeginAction("task:edit", "proposal", "write proposal", expectedHash, requireApproval: true);
        var approveCommand = new Command(Guid.NewGuid(), $"/approve {action.Id:D}");
        var approvedOnce = journal.ExecuteForClient(editor.Token, approveCommand);
        var clientRetry = journal.ExecuteForClient(editor.Token, approveCommand);
        check(ReferenceEquals(approvedOnce, clientRetry) &&
            journal.ActionsFor("task:edit").Single(item => item.Id == action.Id).Approval == ApprovalDecision.Allowed,
            "a client retry replays the same approval receipt and cannot approve twice");

        journal.RevokeClient(editor.Id);
        var revokedRefused = false;
        try { journal.ExecuteForClient(editor.Token, new Command(Guid.NewGuid(), "/status")); }
        catch (InvalidOperationException error) when (error.Message.Contains("revoked", StringComparison.Ordinal))
        { revokedRefused = true; }
        var revokedEvents = false;
        try { _ = journal.ClientEvents(editor.Token, 0); }
        catch (InvalidOperationException error) when (error.Message.Contains("revoked", StringComparison.Ordinal))
        { revokedEvents = true; }
        check(revokedRefused && revokedEvents,
            "a revoked device loses command and event access");

        var mobileStill = journal.ClientEvents(mobile.Token, 0);
        check(mobileStill.Events.Length == journal.Snapshot()!.Events.Length,
            "other devices keep access after one is revoked");

        var reopened = new FixtureJournal(directory, coding: true);
        var duplicateRefused = false;
        try { _ = reopened.RegisterClient("paired-mobile"); }
        catch (InvalidOperationException error) when (error.Message.Contains("already registered", StringComparison.Ordinal))
        { duplicateRefused = true; }
        var reopenedEvents = reopened.ClientEvents(mobile.Token, 0);
        check(duplicateRefused && reopenedEvents.Cursor == journal.Snapshot()!.Events.Length,
            "client registrations survive reopen");

        VerifyLegacyTokenMigration(Path.Combine(directory, "legacy-token-migration"), check);
    }

    private static void VerifyLegacyTokenMigration(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var legacyToken = "legacy-fixture-client-token-plaintext";
        var clientId = Guid.NewGuid();
        var registeredAt = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        var legacyJson = JsonSerializer.Serialize(new
        {
            Run = (FixtureRun?)null,
            Receipts = new Dictionary<Guid, Reply>(),
            Clients = new[]
            {
                new { Id = clientId, Device = "legacy-client", Token = legacyToken,
                    Revoked = false, RegisteredAt = registeredAt }
            }
        });
        var fixturePath = Path.Combine(directory, "fixture.json");
        File.WriteAllText(fixturePath, legacyJson);

        var migrated = new FixtureJournal(directory);
        var afterLoad = File.ReadAllText(fixturePath);
        check(!afterLoad.Contains(legacyToken, StringComparison.Ordinal) &&
              afterLoad.Contains("TokenHash", StringComparison.Ordinal),
            "legacy raw client tokens are removed from disk at load, before any mutation");
        var authorized = true;
        try { _ = migrated.ExecuteForClient(legacyToken, new(Guid.NewGuid(), "/help")); }
        catch (InvalidOperationException) { authorized = false; }
        _ = migrated.RevokeClient(clientId); // A later write must keep only the migrated hash.
        var afterWrite = File.ReadAllText(fixturePath);
        var legacyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacyToken)));
        check(authorized && !afterWrite.Contains(legacyToken, StringComparison.Ordinal) &&
              afterWrite.Contains(legacyHash, StringComparison.Ordinal) && afterWrite.Contains("TokenHash", StringComparison.Ordinal),
            "legacy raw client tokens authenticate after load and stay replaced by hashes on later writes");
    }
}

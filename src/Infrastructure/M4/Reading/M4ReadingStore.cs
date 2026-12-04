using System.Text;
using Harness.Core;
using Harness.Core.M4.Contracts;

namespace Harness.Infrastructure.M4.Reading;

/// <summary>
/// Durable sidecar store (`m4-reading.json`) for shared read position, review-undo records,
/// announcement dedupe ledger, and R1 command receipts. Lives next to `m4-threads.json` and
/// `fixture.json`, never mutates either, and serializes every write atomically via temp-file swap.
/// Read positions and undo records are keyed per (accountId, environmentId, localThreadId);
/// positions are created lazily on first read from that account.
/// </summary>
public sealed class M4ReadingStore
{
    public const string SidecarFileName = "m4-reading.json";
    public const int CurrentSchemaVersion = 1;

    private readonly object gate = new();
    private M4ReadingStoreDocument document;

    public string DirectoryPath { get; }
    public string StorePath { get; }
    public string HostOwnerAccountId { get; }

    public M4ReadingStore(string directory, string hostOwnerAccountId)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("Directory is required.", nameof(directory));
        if (string.IsNullOrWhiteSpace(hostOwnerAccountId))
            throw new ArgumentException("Host owner account ID is required.", nameof(hostOwnerAccountId));

        Directory.CreateDirectory(directory);
        DirectoryPath = Path.GetFullPath(directory);
        StorePath = Path.Combine(DirectoryPath, SidecarFileName);
        HostOwnerAccountId = hostOwnerAccountId;

        var tmp = StorePath + ".tmp";
        if (File.Exists(tmp))
        {
            try { File.Delete(tmp); } catch { }
        }

        document = LoadOrInitialize();
    }

    public M4ReadingStoreDocument Snapshot()
    {
        lock (gate) return document;
    }

    public T Update<T>(Func<M4ReadingStoreDocument, (M4ReadingStoreDocument Updated, T Result)> mutator)
    {
        lock (gate)
        {
            var (updated, result) = mutator(document);
            if (!ReferenceEquals(updated, document))
            {
                SaveDocumentLocked(updated);
            }
            return result;
        }
    }

    public M4EntryAnchor? FindActiveEntryAnchor(string accountId, M4ThreadKey threadKey)
    {
        lock (gate)
        {
            return document.EntryAnchors.FirstOrDefault(a => a.Active &&
                string.Equals(a.AccountId, accountId, StringComparison.Ordinal) &&
                string.Equals(a.EnvironmentId, threadKey.EnvironmentId, StringComparison.Ordinal) &&
                string.Equals(a.LocalThreadId, threadKey.LocalThreadId, StringComparison.Ordinal));
        }
    }

    public M4UndoRecord? FindUndoRecord(M4ThreadKey threadKey, string settlementId)
    {
        lock (gate)
        {
            return document.UndoRecords.FirstOrDefault(r =>
                string.Equals(r.SettlementId, settlementId, StringComparison.Ordinal) &&
                string.Equals(r.EnvironmentId, threadKey.EnvironmentId, StringComparison.Ordinal) &&
                string.Equals(r.LocalThreadId, threadKey.LocalThreadId, StringComparison.Ordinal));
        }
    }

    public M4ReadingReceipt? FindReceipt(string commandId)
    {
        lock (gate)
        {
            return document.Receipts.FirstOrDefault(r =>
                string.Equals(r.CommandId, commandId, StringComparison.Ordinal));
        }
    }

    public M4UnseenAnchor? FindActiveUnseenAnchor(string accountId, M4ThreadKey threadKey)
    {
        lock (gate)
        {
            return document.UnseenAnchors.FirstOrDefault(a => a.Active &&
                string.Equals(a.AccountId, accountId, StringComparison.Ordinal) &&
                string.Equals(a.EnvironmentId, threadKey.EnvironmentId, StringComparison.Ordinal) &&
                string.Equals(a.LocalThreadId, threadKey.LocalThreadId, StringComparison.Ordinal));
        }
    }

    /// <summary>Finds the account's divider record regardless of active state (to detect prior sessions).</summary>
    public M4UnseenAnchor? FindUnseenAnchor(string accountId, M4ThreadKey threadKey)
    {
        lock (gate)
        {
            return document.UnseenAnchors.FirstOrDefault(a =>
                string.Equals(a.AccountId, accountId, StringComparison.Ordinal) &&
                string.Equals(a.EnvironmentId, threadKey.EnvironmentId, StringComparison.Ordinal) &&
                string.Equals(a.LocalThreadId, threadKey.LocalThreadId, StringComparison.Ordinal));
        }
    }

    public M4ReopenedReview? FindActiveReopenedReview(string accountId, M4ThreadKey threadKey)
    {
        lock (gate)
        {
            return document.ReopenedReviews.FirstOrDefault(r => r.Active &&
                string.Equals(r.AccountId, accountId, StringComparison.Ordinal) &&
                string.Equals(r.EnvironmentId, threadKey.EnvironmentId, StringComparison.Ordinal) &&
                string.Equals(r.LocalThreadId, threadKey.LocalThreadId, StringComparison.Ordinal));
        }
    }

    private M4ReadingStoreDocument LoadOrInitialize()
    {
        if (!File.Exists(StorePath))
        {
            return new M4ReadingStoreDocument(
                ContractVersion: M4ContractVersion.Current,
                SchemaVersion: CurrentSchemaVersion,
                HostOwnerAccountId: HostOwnerAccountId,
                EntryAnchors: [],
                UndoRecords: [],
                Announcements: [],
                Receipts: [],
                ReopenedReviews: [],
                UnseenAnchors: []);
        }

        var json = File.ReadAllText(StorePath, Encoding.UTF8);
        var loaded = M4ContractJson.Deserialize<M4ReadingStoreDocument>(json);
        if (!string.Equals(loaded.HostOwnerAccountId, HostOwnerAccountId, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Reading sidecar hostOwnerAccountId '{loaded.HostOwnerAccountId}' does not match '{HostOwnerAccountId}'.");
        }
        return loaded;
    }

    private void SaveDocumentLocked(M4ReadingStoreDocument next)
    {
        var tmp = StorePath + ".tmp";
        var json = M4ContractJson.Serialize(next);
        File.WriteAllText(tmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, StorePath, overwrite: true);
        document = next;
    }
}

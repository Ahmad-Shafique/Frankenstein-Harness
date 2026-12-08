using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public ClientSession RegisterClient(string device)
    {
        lock (gate)
        {
            if ((state.Clients ?? []).Any(client => client.Device == device && !client.Revoked))
                throw new InvalidOperationException($"Client '{device}' is already registered.");
            var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var session = new ClientSession(Guid.NewGuid(), device, HashClientToken(rawToken),
                false, DateTimeOffset.UtcNow);
            Save(state with
            {
                Clients = [.. (state.Clients ?? []), session],
                Run = state.Run == null ? null : Append(state.Run, "Client registered",
                    $"{session.Device} on {FixtureProtocol.ClientProtocol}", messageId: session.Id)
            });
            return session with { Token = rawToken };
        }
    }

    public ClientSession RevokeClient(Guid clientId)
    {
        lock (gate)
        {
            var clients = (state.Clients ?? []).ToArray();
            var index = Array.FindIndex(clients, client => client.Id == clientId);
            if (index < 0) throw new InvalidOperationException("Unknown client.");
            if (clients[index].Revoked) return clients[index];
            clients[index] = clients[index] with { Revoked = true };
            Save(state with
            {
                Clients = clients,
                Run = state.Run == null ? null : Append(state.Run, "Client revoked", clients[index].Device)
            });
            return clients[index];
        }
    }

    private ClientSession ClientForToken(string token)
    {
        var presentedHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        var session = (state.Clients ?? []).SingleOrDefault(client => FixedTimeTokenHashEquals(client.TokenHash, presentedHash))
            ?? throw new InvalidOperationException("Unknown client token.");
        if (session.Revoked) throw new InvalidOperationException("This device's access was revoked.");
        return session;
    }

    private static bool FixedTimeTokenHashEquals(string storedHash, byte[] presentedHash)
    {
        try
        {
            var storedBytes = Convert.FromHexString(storedHash);
            return storedBytes.Length == presentedHash.Length &&
                   CryptographicOperations.FixedTimeEquals(storedBytes, presentedHash);
        }
        catch (FormatException) { return false; }
    }

    private static string HashClientToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

}

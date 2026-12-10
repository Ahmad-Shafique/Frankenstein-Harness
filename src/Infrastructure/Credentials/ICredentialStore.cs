namespace Harness.Infrastructure.Credentials;

/// <summary>Reads provider credentials by their saved, non-secret target name.</summary>
public interface ICredentialStore
{
    string ReadGenericPassword(string target);
}

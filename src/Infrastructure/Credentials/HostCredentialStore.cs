namespace Harness.Infrastructure.Credentials;

/// <summary>Creates the credential reader for the current host.</summary>
public static class HostCredentialStore
{
    public static ICredentialStore CreateDefault()
    {
        if (OperatingSystem.IsWindows()) return new WindowsCredentialStore();
        if (OperatingSystem.IsLinux()) return new LinuxSecretServiceCredentialStore();
        throw new PlatformNotSupportedException("No credential store is configured for this host.");
    }
}

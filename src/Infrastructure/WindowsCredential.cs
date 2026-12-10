using System.Runtime.Versioning;
using Harness.Infrastructure.Credentials;

namespace Harness.Infrastructure;

[SupportedOSPlatform("windows")]
public static class WindowsCredential
{
    public static string ReadGenericPassword(string target) =>
        new WindowsCredentialStore().ReadGenericPassword(target);
}

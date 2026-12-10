using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Harness.Infrastructure.Credentials;

[SupportedOSPlatform("windows")]
public sealed class WindowsCredentialStore : ICredentialStore
{
    public string ReadGenericPassword(string target)
    {
        const int generic = 1;
        if (!CredRead(target, generic, 0, out var pointer))
            throw new IOException($"Windows credential lookup failed ({Marshal.GetLastWin32Error()}).");
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            if (credential.Blob == IntPtr.Zero || credential.BlobSize <= 0 || credential.BlobSize % 2 != 0)
                throw new IOException("Windows credential has no UTF-16 password.");
            return Marshal.PtrToStringUni(credential.Blob, credential.BlobSize / 2)!.TrimEnd('\0');
        }
        finally
        {
            CredFree(pointer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int BlobSize;
        public IntPtr Blob;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);
}

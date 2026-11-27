using System;
using System.Runtime.InteropServices;
using System.Text;

namespace OutlookAccountManager.Services;

// Passwords live ONLY in Windows Credential Manager (CredWrite /
// CredRead / CredDelete). They are never written to the database, to
// logs, or to export files in plain text.
public static class CredentialService
{
    private const string Prefix = "OutlookAccountManager:";

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredWrite(ref CREDENTIAL cred, uint flags);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credPtr);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr cred);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags; public uint Type;
        public string TargetName; public string Comment;
        public long LastWritten; public uint CredentialBlobSize;
        public IntPtr CredentialBlob; public uint Persist;
        public uint AttributeCount; public IntPtr Attributes;
        public string TargetAlias; public string UserName;
    }

    public static void Save(string email, string password)
    {
        var bytes = Encoding.Unicode.GetBytes(password);
        var blob = Marshal.AllocCoTaskMem(bytes.Length);
        Marshal.Copy(bytes, 0, blob, bytes.Length);
        var cred = new CREDENTIAL
        {
            Type = 1, TargetName = Prefix + email, UserName = email,
            CredentialBlobSize = (uint)bytes.Length, CredentialBlob = blob, Persist = 2
        };
        try
        {
            if (!CredWrite(ref cred, 0))
                throw new InvalidOperationException("Windows Credential Manager could not save the password (error " + Marshal.GetLastWin32Error() + ").");
        }
        finally { Marshal.FreeCoTaskMem(blob); Array.Clear(bytes, 0, bytes.Length); }
    }

    public static string? Read(string email)
    {
        if (!CredRead(Prefix + email, 1, 0, out var ptr)) return null;
        try
        {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(ptr);
            if (cred.CredentialBlob == IntPtr.Zero || cred.CredentialBlobSize == 0) return null;
            var bytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
            return Encoding.Unicode.GetString(bytes);
        }
        finally { CredFree(ptr); }
    }

    public static void Delete(string email)
    {
        CredDelete(Prefix + email, 1, 0);
    }
}

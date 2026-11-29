using System;
using System.Runtime.InteropServices;
using System.Text;

namespace OutlookAccountManager.Services;

// Passwords live ONLY in Windows Credential Manager (CredWrite /
// CredRead / CredDelete). They are never written to the database or
// to logs. They reach a plain-text export file ONLY when the user
// explicitly opts in (v0.16 Task 4 — "Include passwords" checkbox,
// default CHECKED, plus a Yes/No confirm at export time).
//
// v0.16 (Task 5): the SAME store holds the two-step-verification
// secrets — the TOTP secret KEY and the recovery code — under their
// own targets, never the database and never the same target as the
// password:
//   OutlookAccountManager:2fa:<email>       — TOTP secret key
//   OutlookAccountManager:recovery:<email>  — wizard recovery code
// The 6-digit TOTP CODE is never stored anywhere (it changes every
// 30 seconds — storing it would be useless); only the KEY it is made
// from is saved, and TotpService generates a fresh code from it.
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

    // Target names (public so tests can assert the shape without
    // touching Win32 — the actual write/read only runs on Windows).
    public static string TwoFactorTarget(string email) => Prefix + "2fa:" + email;
    public static string RecoveryCodeTarget(string email) => Prefix + "recovery:" + email;

    // v0.20: the ACTIVATED LICENSE KEY lives here too — target
    // OutlookAccountManager:license, stored as JSON (key, licenseId,
    // validatedUtc, expiresAt, deviceLimit, devicesUsed). Never in
    // the database, never in settings.json, never in logs.
    public static string LicenseTarget => Prefix + "license";
    public static void SaveLicense(string json) => SaveTarget(LicenseTarget, "license", json);
    public static string? ReadLicense() => ReadTarget(LicenseTarget);
    public static void DeleteLicense() => DeleteTarget(LicenseTarget);

    public static void SaveTwoFactorKey(string email, string key) => SaveTarget(TwoFactorTarget(email), email, key);
    public static string? ReadTwoFactorKey(string email) => ReadTarget(TwoFactorTarget(email));
    public static void DeleteTwoFactorKey(string email) => DeleteTarget(TwoFactorTarget(email));
    public static void SaveRecoveryCode(string email, string code) => SaveTarget(RecoveryCodeTarget(email), email, code);
    public static string? ReadRecoveryCode(string email) => ReadTarget(RecoveryCodeTarget(email));
    public static void DeleteRecoveryCode(string email) => DeleteTarget(RecoveryCodeTarget(email));

    private static void SaveTarget(string target, string userName, string value)
    {
        var bytes = Encoding.Unicode.GetBytes(value);
        var blob = Marshal.AllocCoTaskMem(bytes.Length);
        Marshal.Copy(bytes, 0, blob, bytes.Length);
        var cred = new CREDENTIAL
        {
            Type = 1, TargetName = target, UserName = userName,
            CredentialBlobSize = (uint)bytes.Length, CredentialBlob = blob, Persist = 2
        };
        try
        {
            if (!CredWrite(ref cred, 0))
                throw new InvalidOperationException("Windows Credential Manager could not save the credential (error " + Marshal.GetLastWin32Error() + ").");
        }
        finally { Marshal.FreeCoTaskMem(blob); Array.Clear(bytes, 0, bytes.Length); }
    }

    private static string? ReadTarget(string target)
    {
        if (!CredRead(target, 1, 0, out var ptr)) return null;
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

    private static void DeleteTarget(string target) => CredDelete(target, 1, 0);

    public static void Save(string email, string password) => SaveTarget(Prefix + email, email, password);

    public static string? Read(string email) => ReadTarget(Prefix + email);

    public static void Delete(string email) => DeleteTarget(Prefix + email);
}

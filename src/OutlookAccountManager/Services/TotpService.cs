using System;
using System.Security.Cryptography;
using System.Text;

namespace OutlookAccountManager.Services;

// Time-based one-time passwords (RFC 6238, 6 digits, 30-second step,
// HMAC-SHA1) — the code an authenticator app shows for a Microsoft
// two-step-verification setup.
//
// PURE C# — HMACSHA1 + a hand-written Base32 decoder, ZERO NuGet
// packages (the same no-dependency rule as the CDP driver). The
// TOTP *secret key* is what gets saved (Windows Credential Manager,
// see CredentialService) — the 6-digit CODE is never stored anywhere:
// it expires 30 seconds after it is made, so storing it would be
// useless. Every call site generates a fresh code from the saved key
// at the moment Microsoft asks for it, then forgets it.
//
// Test vectors (RFC 6238, Appendix B — secret is the ASCII string
// "12345678901234567890", Base32 "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ").
// The RFC prints 8-digit codes; a 6-digit app shows their LAST 6
// digits (binary % 1,000,000):
//   T=59          -> 94287082 (6-digit: 287082)
//   T=1111111109  -> 07081804 (6-digit: 081804)
//   T=1111111111  -> 14050471 (6-digit: 050471)
//   T=1234567890  -> 89005924 (6-digit: 005924)
//   T=2000000000  -> 69279037 (6-digit: 279037)
//   T=20000000000 -> 65353130 (6-digit: 353130)
// Covered by tests/TwoFactorTest (links this file, no copy).
public static class TotpService
{
    public const int Digits = 6;
    public const int StepSeconds = 30;

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    // Microsoft shows the secret grouped with spaces (e.g. "ABCD EFGH
    // IJKL MNOP") and sometimes with dashes — strip both, uppercase,
    // then decode. Returns null when the text is not valid Base32.
    public static byte[]? DecodeSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret)) return null;
        var clean = new StringBuilder(secret.Length);
        foreach (var ch in secret)
        {
            if (ch == ' ' || ch == '-' || ch == '\t' || ch == '\n' || ch == '\r') continue;
            clean.Append(char.ToUpperInvariant(ch));
        }
        var s = clean.ToString();
        if (s.Length < 16) return null;
        foreach (var ch in s)
            if (Base32Alphabet.IndexOf(ch) < 0) return null;
        // Base32: 8 chars -> 5 bytes. Drop any trailing partial group
        // (Microsoft keys are full-length; a short tail is padding noise).
        var outLen = s.Length * 5 / 8;
        var bytes = new byte[outLen];
        int buffer = 0, bitsLeft = 0, index = 0;
        foreach (var ch in s)
        {
            buffer = (buffer << 5) | Base32Alphabet.IndexOf(ch);
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                if (index < outLen) bytes[index++] = (byte)(buffer >> bitsLeft);
            }
        }
        if (index == 0) return null;
        if (index < outLen) Array.Resize(ref bytes, index);
        return bytes;
    }

    // 6-digit code for one Unix timestamp (seconds). The counter is
    // floor(time / 30); the HMAC-SHA1 dynamic truncation is exactly
    // RFC 4226 §5.4. Returns null when the secret does not decode.
    public static string? GenerateCode(string? secret, long unixSeconds)
    {
        var key = DecodeSecret(secret);
        if (key == null) return null;
        var counter = unixSeconds / StepSeconds;
        var counterBytes = new byte[8];
        for (var i = 7; i >= 0; i--)
        {
            counterBytes[i] = (byte)(counter & 0xFF);
            counter >>= 8;
        }
        using var hmac = new HMACSHA1(key);
        var hash = hmac.ComputeHash(counterBytes);
        var offset = hash[hash.Length - 1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24)
            | ((hash[offset + 1] & 0xFF) << 16)
            | ((hash[offset + 2] & 0xFF) << 8)
            | (hash[offset + 3] & 0xFF);
        var code = binary % 1_000_000;
        Array.Clear(key, 0, key.Length);
        Array.Clear(hash, 0, hash.Length);
        return code.ToString("D6");
    }

    // Current code (UTC now). Call this at the moment Microsoft asks
    // for the code — never cache the result.
    public static string? GenerateCode(string? secret) =>
        GenerateCode(secret, DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    // Seconds until the current code expires (0-30). The fill driver
    // waits for a fresh window (>= 10 s left) before entering a code,
    // so Microsoft never receives a code that dies mid-submit.
    public static int SecondsRemaining(DateTimeOffset utcNow) =>
        StepSeconds - (int)(utcNow.ToUnixTimeSeconds() % StepSeconds);

    // Looks like a real TOTP secret (Base32, plausible length) — used
    // before saving a key the page showed, so a half-read or garbage
    // string is never stored as the account's only 2FA key.
    public static bool LooksLikeSecret(string? secret)
    {
        var key = DecodeSecret(secret);
        if (key == null) return false;
        var ok = key.Length >= 10;
        Array.Clear(key, 0, key.Length);
        return ok;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

// Manual-verification workflow: automation pauses, the browser window
// stays open, the user completes the step, then presses Resume.
// Nothing here bypasses a CAPTCHA, OTP or phone check.
//
// v0.16 (Task 3): pauses are tracked PER EMAIL, not as one global flag.
// The old service had a single State/AccountEmail: a second window's
// Require() silently overwrote the first window's pause, and one
// Resume() cleared the pill even while another window was still
// waiting. Now every paused email is kept in _paused (insertion
// order); the pill/banner always show the MOST RECENT pause, and
// clearing one email re-displays the next still-waiting one instead
// of pretending nothing is paused. The public State/AccountEmail/
// IsPaused/StatusText surface still describe the DISPLAYED pause, so
// UpdateVerificationUi() is unchanged.
//
// Invariant: _paused non-empty => IsPaused true and State/AccountEmail
// mirror _paused's last entry. _paused empty => State is a terminal
// state (None / Completed / LoginSuccessful / LoginFailed).
public sealed class VerificationService
{
    // Paused emails in Require() order (case-insensitive keys).
    private readonly Dictionary<string, VerificationState> _paused = new(StringComparer.OrdinalIgnoreCase);

    public VerificationState State { get; private set; } = VerificationState.None;
    public string AccountEmail { get; private set; } = "";
    public bool IsPaused => State is VerificationState.WaitingCaptcha or VerificationState.WaitingPhone
        or VerificationState.WaitingOtp or VerificationState.WaitingRecoveryEmail
        or VerificationState.WaitingSecurityConfirmation
        or VerificationState.WaitingPressHold or VerificationState.WaitingUsernameTaken
        or VerificationState.WaitingTwoFactorIdentity or VerificationState.WaitingTwoFactorHelp;

    public string StatusText => State switch
    {
        VerificationState.None => L.T("Verify_None"),
        VerificationState.WaitingCaptcha => L.T("Verify_Captcha"),
        VerificationState.WaitingPhone => L.T("Verify_Phone"),
        VerificationState.WaitingOtp => L.T("Verify_Otp"),
        VerificationState.WaitingRecoveryEmail => L.T("Verify_Recovery"),
        VerificationState.WaitingSecurityConfirmation => L.T("Verify_Security"),
        VerificationState.WaitingPressHold => L.T("Verify_PressHold"),
        VerificationState.WaitingUsernameTaken => L.T("Verify_Taken"),
        VerificationState.WaitingDobNext => L.T("Verify_DobNext"),
        // v0.50 (Item 9): the notice is showing but its OK button
        // could not be found — the user clicks OK himself.
        VerificationState.WaitingNotice => L.T("Verify_Notice"),
        // v0.16 (Task 5): the 2FA wizard wants an identity code first
        // (recovery email / phone) — the USER's step, never automated.
        VerificationState.WaitingTwoFactorIdentity => L.T("Verify_TwoFactorIdentity"),
        VerificationState.WaitingTwoFactorHelp => L.T("Verify_TwoFactorHelp"),
        VerificationState.Completed => L.T("Verify_Completed"),
        VerificationState.LoginSuccessful => L.T("Verify_LoginOk"),
        VerificationState.LoginFailed => L.T("Verify_LoginFail"),
        _ => State.ToString()
    };

    // Fill-engine / driver kind string -> pause state (F3). The old
    // mapping called everything that was not phone/otp "CAPTCHA":
    // "recovery" never reached WaitingRecoveryEmail (dead state),
    // "presshold" told the user to complete a CAPTCHA, and "taken"
    // did the same. Every kind the engines raise is mapped here.
    public static VerificationState StateForKind(string? kind) => kind switch
    {
        "phone" => VerificationState.WaitingPhone,
        "otp" => VerificationState.WaitingOtp,
        "recovery" or "recovery-skip" or "recovery-email" => VerificationState.WaitingRecoveryEmail,
        "presshold" => VerificationState.WaitingPressHold,
        "taken" => VerificationState.WaitingUsernameTaken,
        // v0.43 (Item 10): DOB Next clicked 3 times without advancing.
        "dobnext" => VerificationState.WaitingDobNext,
        // v0.50 (Item 9): the notice is showing but its OK button
        // could not be found.
        "notice" => VerificationState.WaitingNotice,
        // v0.16 (Task 5): the 2FA wizard's identity-verify step, and
        // the wizard-needs-the-user step (sign in / no Other option).
        "twofactor-identity" => VerificationState.WaitingTwoFactorIdentity,
        "twofactor-help" => VerificationState.WaitingTwoFactorHelp,
        _ => VerificationState.WaitingCaptcha
    };

    // Number of emails currently paused (for tests / diagnostics).
    public int PausedCount => _paused.Count;

    public bool IsPausedFor(string email) =>
        !string.IsNullOrEmpty(email) && _paused.ContainsKey(email);

    public void Require(VerificationState state, string email)
    {
        if (string.IsNullOrEmpty(email)) { State = state; AccountEmail = ""; return; }
        // Re-require moves the email to the end: the newest pause is
        // always the displayed one.
        _paused.Remove(email);
        _paused[email] = state;
        ShowPaused(email, state);
    }

    // Clear the pause for ONE email (fill finished / blocked / window
    // closed / account deleted for that email). If other emails are
    // still paused, the pill re-displays the next one instead of
    // going Ready. No-op when the email was never paused.
    public void ClearFor(string email)
    {
        if (string.IsNullOrEmpty(email)) return;
        if (!_paused.Remove(email)) return;
        if (_paused.Count == 0) { State = VerificationState.None; AccountEmail = ""; return; }
        var last = _paused.Last();
        ShowPaused(last.Key, last.Value);
    }

    // A taken username was retried with a free variant: the pause
    // follows the new email, so a later ClearFor(new email) finds it.
    // No-op when the old email was never paused.
    public void RekeyEmail(string oldEmail, string newEmail)
    {
        if (string.IsNullOrEmpty(oldEmail) || string.IsNullOrEmpty(newEmail)) return;
        if (string.Equals(oldEmail, newEmail, StringComparison.OrdinalIgnoreCase)) return;
        if (!_paused.TryGetValue(oldEmail, out var state)) return;
        _paused.Remove(oldEmail);
        _paused[newEmail] = state;
        if (string.Equals(AccountEmail, oldEmail, StringComparison.OrdinalIgnoreCase))
            AccountEmail = newEmail;
    }

    public void Resume()
    {
        if (!IsPaused) return;
        // Resume clears ONLY the displayed pause (F7): another window
        // may still be waiting, and the pill must then show it.
        // The stale-email bug (F8): the old Resume() left AccountEmail
        // behind, so the banner could resurface a finished account.
        var displayed = AccountEmail;
        if (!string.IsNullOrEmpty(displayed)) _paused.Remove(displayed);
        if (_paused.Count > 0)
        {
            var last = _paused.Last();
            ShowPaused(last.Key, last.Value);
            return;
        }
        State = VerificationState.Completed;
        AccountEmail = "";
    }

    public void MarkLogin(bool success, string email)
    {
        // The answered account leaves the paused set; a still-waiting
        // pause (another window) takes over the pill instead of the
        // login verdict hiding it.
        if (!string.IsNullOrEmpty(email)) _paused.Remove(email);
        if (_paused.Count > 0)
        {
            var last = _paused.Last();
            ShowPaused(last.Key, last.Value);
            return;
        }
        State = success ? VerificationState.LoginSuccessful : VerificationState.LoginFailed;
        AccountEmail = email;
    }

    public void Clear()
    {
        _paused.Clear();
        State = VerificationState.None;
        AccountEmail = "";
    }

    private void ShowPaused(string email, VerificationState state)
    {
        State = state;
        AccountEmail = email;
    }
}

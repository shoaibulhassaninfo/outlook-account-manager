using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

// Manual-verification workflow: automation pauses, the browser window
// stays open, the user completes the step, then presses Resume.
// Nothing here bypasses a CAPTCHA, OTP or phone check.
public sealed class VerificationService
{
    public VerificationState State { get; private set; } = VerificationState.None;
    public string AccountEmail { get; private set; } = "";
    public bool IsPaused => State is VerificationState.WaitingCaptcha or VerificationState.WaitingPhone
        or VerificationState.WaitingOtp or VerificationState.WaitingRecoveryEmail
        or VerificationState.WaitingSecurityConfirmation;

    public string StatusText => State switch
    {
        VerificationState.None => "No verification pending.",
        VerificationState.WaitingCaptcha => "Waiting for CAPTCHA - complete it in the browser window, then press Resume.",
        VerificationState.WaitingPhone => "Waiting for phone verification - complete it in the browser window, then press Resume.",
        VerificationState.WaitingOtp => "Waiting for OTP - enter the code in the browser window, then press Resume.",
        VerificationState.WaitingRecoveryEmail => "Waiting for recovery email verification - complete it, then press Resume.",
        VerificationState.WaitingSecurityConfirmation => "Waiting for security confirmation - complete it, then press Resume.",
        VerificationState.Completed => "Verification completed.",
        VerificationState.LoginSuccessful => "Login successful.",
        VerificationState.LoginFailed => "Login failed - check the message and retry.",
        _ => State.ToString()
    };

    public void Require(VerificationState state, string email)
    {
        State = state; AccountEmail = email;
    }

    public void Resume()
    {
        if (IsPaused) State = VerificationState.Completed;
    }

    public void MarkLogin(bool success, string email)
    {
        State = success ? VerificationState.LoginSuccessful : VerificationState.LoginFailed;
        AccountEmail = email;
    }

    public void Clear() { State = VerificationState.None; AccountEmail = ""; }
}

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
        VerificationState.None => L.T("Verify_None"),
        VerificationState.WaitingCaptcha => L.T("Verify_Captcha"),
        VerificationState.WaitingPhone => L.T("Verify_Phone"),
        VerificationState.WaitingOtp => L.T("Verify_Otp"),
        VerificationState.WaitingRecoveryEmail => L.T("Verify_Recovery"),
        VerificationState.WaitingSecurityConfirmation => L.T("Verify_Security"),
        VerificationState.Completed => L.T("Verify_Completed"),
        VerificationState.LoginSuccessful => L.T("Verify_LoginOk"),
        VerificationState.LoginFailed => L.T("Verify_LoginFail"),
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

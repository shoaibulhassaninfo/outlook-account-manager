// Paused-pill state-machine test (v0.16 Task 3).
// Every exit path must end Ready: pause -> exit -> pill Ready.
// Runs on plain .NET 8 (no WPF): links the REAL VerificationService.cs
// + Models.cs, with a stub L that returns the key (the real L needs
// Application.Current). Exit 0 only if every case passes.
using OutlookAccountManager.Models;
using OutlookAccountManager.Services;

namespace OutlookAccountManager.Services;

// Stub L: the real LanguageService needs WPF. Returning the key keeps
// StatusText assertions meaningful (they prove the service asks for
// the RIGHT key, e.g. Verify_PressHold for a press-and-hold pause).
public static class L
{
    public static string T(string key, params object[] args)
    {
        if (args == null || args.Length == 0) return key;
        try { return string.Format(key, args); } catch { return key; }
    }
}

internal static class Program
{
    private static int _failures;

    private static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name);
        if (!ok) _failures++;
    }

    private static int Main()
    {
        const string a = "amelia@outlook.com";
        const string b = "ben@outlook.com";

        // 1. Fresh service: nothing paused.
        var v = new VerificationService();
        Check(v.State == VerificationState.None && !v.IsPaused
              && v.PausedCount == 0 && v.AccountEmail == "",
              "fresh: None, not paused, count 0, no email");

        // 2. One pause: displayed, status text is the CAPTCHA key.
        v.Require(VerificationState.WaitingCaptcha, a);
        Check(v.IsPaused && v.State == VerificationState.WaitingCaptcha
              && v.AccountEmail == a && v.StatusText == "Verify_Captcha"
              && v.PausedCount == 1 && v.IsPausedFor(a),
              "Require captcha: displayed, key Verify_Captcha, count 1");

        // 3. A second window pauses: the NEWEST pause is displayed,
        //    the first is kept (the old global flag overwrote it).
        v.Require(VerificationState.WaitingPhone, b);
        Check(v.State == VerificationState.WaitingPhone && v.AccountEmail == b
              && v.PausedCount == 2 && v.IsPausedFor(a) && v.IsPausedFor(b),
              "second pause: newest displayed, first kept, count 2");

        // 4. ClearFor(first) — the exit path for a finished/blocked
        //    flow — leaves the second pause displayed, not Ready.
        v.ClearFor(a);
        Check(v.IsPaused && v.State == VerificationState.WaitingPhone
              && v.AccountEmail == b && v.PausedCount == 1
              && !v.IsPausedFor(a) && v.IsPausedFor(b),
              "ClearFor(first): second pause takes over, count 1");

        // 5. Resume clears ONLY the displayed pause (F7); with nothing
        //    left the pill is Completed and the email is cleared (F8 —
        //    the old Resume left AccountEmail behind, so the banner
        //    could resurface a finished account).
        v.Resume();
        Check(!v.IsPaused && v.State == VerificationState.Completed
              && v.AccountEmail == "" && v.PausedCount == 0,
              "Resume: displayed cleared, Completed, stale email gone");
        v.Resume();
        Check(v.State == VerificationState.Completed && v.PausedCount == 0,
              "second Resume: no-op, still Completed");

        // 6. ClearFor on an unknown email is a no-op.
        v = new VerificationService();
        v.Require(VerificationState.WaitingCaptcha, a);
        v.ClearFor("nobody@outlook.com");
        Check(v.IsPaused && v.PausedCount == 1 && v.AccountEmail == a,
              "ClearFor(unknown): no-op");

        // 7. MarkLogin with another pause pending: the answered
        //    account leaves, the still-waiting pause takes over.
        v.Require(VerificationState.WaitingOtp, b);
        v.MarkLogin(true, b);
        Check(v.IsPaused && v.State == VerificationState.WaitingCaptcha
              && v.AccountEmail == a && v.PausedCount == 1,
              "MarkLogin(other pending): first pause takes over");

        // 8. Rekey: a taken retry renamed the account — the pause
        //    follows the new email, or a later clear would miss it.
        v = new VerificationService();
        v.Require(VerificationState.WaitingUsernameTaken, "emma05@outlook.com");
        v.RekeyEmail("emma05@outlook.com", "emma47@outlook.com");
        Check(v.IsPausedFor("emma47@outlook.com")
              && !v.IsPausedFor("emma05@outlook.com")
              && v.AccountEmail == "emma47@outlook.com"
              && v.State == VerificationState.WaitingUsernameTaken,
              "RekeyEmail: pause follows the renamed email");
        v.RekeyEmail("ghost@outlook.com", "other@outlook.com");
        Check(v.PausedCount == 1, "RekeyEmail(unknown): no-op");

        // 9. Clear() clears everything (Stop All).
        v.Require(VerificationState.WaitingPhone, b);
        Check(v.PausedCount == 2, "two pauses before Clear()");
        v.Clear();
        Check(!v.IsPaused && v.PausedCount == 0
              && v.State == VerificationState.None && v.AccountEmail == "",
              "Clear(): all pauses gone, pill Ready");

        // 10. Kind mapping (F3) — every kind the engines raise.
        Check(VerificationService.StateForKind("phone") == VerificationState.WaitingPhone, "StateForKind phone");
        Check(VerificationService.StateForKind("otp") == VerificationState.WaitingOtp, "StateForKind otp");
        Check(VerificationService.StateForKind("recovery") == VerificationState.WaitingRecoveryEmail, "StateForKind recovery");
        Check(VerificationService.StateForKind("recovery-skip") == VerificationState.WaitingRecoveryEmail, "StateForKind recovery-skip");
        Check(VerificationService.StateForKind("recovery-email") == VerificationState.WaitingRecoveryEmail, "StateForKind recovery-email");
        Check(VerificationService.StateForKind("presshold") == VerificationState.WaitingPressHold, "StateForKind presshold");
        Check(VerificationService.StateForKind("taken") == VerificationState.WaitingUsernameTaken, "StateForKind taken");
        Check(VerificationService.StateForKind("captcha") == VerificationState.WaitingCaptcha, "StateForKind captcha");
        Check(VerificationService.StateForKind("something-new") == VerificationState.WaitingCaptcha, "StateForKind unknown -> captcha");
        Check(VerificationService.StateForKind(null) == VerificationState.WaitingCaptcha, "StateForKind null -> captcha");

        // 11. The two new states ARE pauses (IsPaused) and ask for
        //     their own strings — never the CAPTCHA text (F3).
        v = new VerificationService();
        v.Require(VerificationState.WaitingPressHold, a);
        Check(v.IsPaused && v.StatusText == "Verify_PressHold",
              "presshold pause: IsPaused, key Verify_PressHold");
        v.Require(VerificationState.WaitingUsernameTaken, a);
        Check(v.IsPaused && v.StatusText == "Verify_Taken",
              "taken pause: IsPaused, key Verify_Taken");

        // 12. Exit-path simulation (F1/F2): pause -> FillFinished /
        //     FillBlocked / window Closed -> pill Ready.
        v = new VerificationService();
        v.Require(VerificationService.StateForKind("captcha"), a);
        v.ClearFor(a); // FillFinished
        Check(!v.IsPaused && v.State == VerificationState.None,
              "exit FillFinished: pause -> Ready");
        v.Require(VerificationService.StateForKind("presshold"), a);
        v.ClearFor(a); // FillBlocked
        Check(!v.IsPaused && v.State == VerificationState.None,
              "exit FillBlocked: pause -> Ready");
        v.Require(VerificationService.StateForKind("recovery"), a);
        v.Require(VerificationService.StateForKind("otp"), b);
        v.ClearFor(a); // one window closed, the other still waiting
        Check(v.IsPaused && v.AccountEmail == b,
              "exit one of two: other pause still displayed");
        v.ClearFor(b); // last window closed
        Check(!v.IsPaused && v.State == VerificationState.None,
              "exit last window: pause -> Ready");

        // 13. Require with no email keeps the state but no account.
        v = new VerificationService();
        v.Require(VerificationState.WaitingCaptcha, "");
        Check(v.IsPaused && v.AccountEmail == "" && v.PausedCount == 0,
              "Require(no email): paused, no account, count 0");

        Console.WriteLine(_failures == 0
            ? "PausedPillTest OK (all cases passed)."
            : $"PausedPillTest FAILED ({_failures} case(s)).");
        return _failures == 0 ? 0 : 1;
    }
}

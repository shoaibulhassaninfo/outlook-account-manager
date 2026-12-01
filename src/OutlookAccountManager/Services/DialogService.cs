using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using OutlookAccountManager.Views;

namespace OutlookAccountManager.Services;

/// <summary>
/// Single styled dialog/toast system (v0.10) — every popup in the app
/// goes through here, so no default Windows MessageBox is ever shown:
///   Show / ShowInfo / ShowWarning / ShowError / ShowQuestion — modal
///     styled AppDialog, same result semantics as MessageBox.
///   Confirm — Yes/No question, returns true on Yes.
///   Toast — non-modal success/info toast (auto-dismiss), for the old
///     "saved / done" MessageBox popups.
/// Thread-safe: calls from background threads are marshalled to the UI
/// thread. Owner is the active window (else MainWindow); with no window
/// at all (early startup crash) the dialog still shows centred.
/// </summary>
public static class DialogService
{
    private static readonly List<AppToast> _toasts = new();

    public static MessageBoxResult Show(string message, string title,
        MessageBoxButton button = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.Information,
        string? okText = null, string? cancelText = null)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
            return dispatcher.Invoke(() => Show(message, title, button, image, okText, cancelText));
        var dlg = new AppDialog(message, title, button, image, okText, cancelText);
        // v0.40 (Item 8): the owner used to be whatever window was
        // ACTIVE — at completion time that is often the creation
        // BrowserWindow, so the modal centred on (or behind) the
        // browser window, with no taskbar button to find it by,
        // while the main window sat disabled: "the tool is stuck
        // and the pop-up does not click". The MainWindow owns the
        // dialog whenever it is visible; Topmost keeps the dialog
        // above the browser window until it is dismissed.
        var owner = MainWindowOrActive();
        if (owner != null && owner.IsVisible && !ReferenceEquals(owner, dlg)) dlg.Owner = owner;
        dlg.Topmost = true;
        dlg.ShowDialog();
        return dlg.Result;
    }

    public static MessageBoxResult ShowInfo(string message, string title) =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public static MessageBoxResult ShowWarning(string message, string title) =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public static MessageBoxResult ShowError(string message, string title) =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    public static MessageBoxResult ShowQuestion(string message, string title) =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Question);

    public static bool Confirm(string message, string title) =>
        Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    // v0.41 (Item F): the finish confirm — 15-second countdown, expiry
    // means STAY OPEN. Returns true only when the user clicks Close.
    // Same owner + Topmost placement as Show (v0.40 Item 8): the
    // MainWindow owns it, so it can never hide behind the browser.
    public static bool ShowFinishConfirm(string email)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
            return dispatcher.Invoke(() => ShowFinishConfirm(email));
        var dlg = new FinishConfirmDialog(email);
        var owner = MainWindowOrActive();
        if (owner != null && owner.IsVisible && !ReferenceEquals(owner, dlg)) dlg.Owner = owner;
        dlg.Topmost = true;
        dlg.ShowDialog();
        return dlg.CloseChosen;
    }

    public static void Toast(string message, string? title = null)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => Toast(message, title));
            return;
        }
        var toast = new AppToast(message, title);
        toast.Loaded += (_, _) => PositionToast(toast);
        toast.Closed += (_, _) =>
        {
            _toasts.Remove(toast);
            foreach (var open in _toasts.ToList()) PositionToast(open);
        };
        _toasts.Add(toast);
        toast.Show();
    }

    private static Window? ActiveWindow()
    {
        try
        {
            var app = Application.Current;
            if (app == null) return null;
            foreach (Window w in app.Windows)
                if (w.IsActive) return w;
            return app.MainWindow;
        }
        catch { return null; }
    }

    // v0.40 (Item 8): modal dialogs belong to the MainWindow, not to
    // whichever window happens to be active (often the creation
    // BrowserWindow at completion time). Falls back to the active
    // window when the MainWindow is not visible (e.g. early startup).
    private static Window? MainWindowOrActive()
    {
        try
        {
            var app = Application.Current;
            if (app == null) return null;
            var main = app.MainWindow;
            if (main != null && main.IsVisible) return main;
            return ActiveWindow();
        }
        catch { return null; }
    }

    private static void PositionToast(AppToast toast)
    {
        var owner = ActiveWindow();
        Rect area = owner != null && owner.IsVisible
            ? new Rect(owner.Left, owner.Top, owner.Width, owner.Height)
            : SystemParameters.WorkArea;
        double bottom = area.Bottom - 16;
        foreach (var open in _toasts)
        {
            if (ReferenceEquals(open, toast)) break;
            bottom -= open.ActualHeight + 8;
        }
        toast.Left = area.Right - 340 - 16;
        toast.Top = bottom - toast.ActualHeight;
    }
}

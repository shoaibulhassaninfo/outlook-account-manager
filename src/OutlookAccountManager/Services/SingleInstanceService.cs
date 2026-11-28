using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace OutlookAccountManager.Services;

/// <summary>
/// Single instance (v0.10): double-clicking the desktop icon while the
/// app is already running must NOT open a second window — the running
/// window comes to the front instead.
/// Mechanism: a named Mutex (Local\...) decides who is first; the first
/// instance runs a named-pipe server; a second instance signals "SHOW"
/// through the pipe and exits immediately (no window, no popup).
/// Restore covers every state the main window can be in: minimized →
/// Normal, hidden → Show, then Activate + SetForegroundWindow (+ a brief
/// Topmost flash in case Windows refuses the foreground switch).
/// NOTE: the app has no tray icon (the MinimizeToTray setting is stored
/// but no tray is implemented), so there is no tray state to restore from.
/// </summary>
public static class SingleInstanceService
{
    public const string MutexName = @"Local\OutlookAccountManager-SingleInstance-v1";
    public const string PipeName = "OutlookAccountManager-Show-v1";

    private static Mutex? _mutex;
    private static CancellationTokenSource? _pipeCts;

    public static event Action? ActivateRequested;

    /// <summary>True when this is the first (only) instance.</summary>
    public static bool TryAcquire()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        return createdNew;
    }

    public static void Release()
    {
        try { _pipeCts?.Cancel(); } catch { }
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        _mutex = null;
    }

    /// <summary>First instance only: listen for SHOW signals from later launches.</summary>
    public static void StartPipeServer()
    {
        _pipeCts = new CancellationTokenSource();
        var token = _pipeCts.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Message, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                    using var reader = new StreamReader(server);
                    var msg = await reader.ReadToEndAsync(token).ConfigureAwait(false);
                    if (msg.Trim() == "SHOW") ActivateRequested?.Invoke();
                }
                catch (OperationCanceledException) { break; }
                catch (Exception)
                {
                    try { await Task.Delay(200, token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                }
            }
        }, token);
    }

    /// <summary>Second instance only: tell the running instance to show itself.</summary>
    public static void SignalExistingInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(2000);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.Write("SHOW");
        }
        catch
        {
            // The first instance may still be starting its pipe server;
            // nothing to show — the second instance just exits quietly.
        }
    }

    /// <summary>Bring the running main window to the front. Safe to call
    /// from any thread (marshals to the UI thread).</summary>
    public static void ActivateMainWindow()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null) return;
        if (!dispatcher.CheckAccess()) { dispatcher.Invoke(ActivateMainWindow); return; }
        var win = Application.Current?.MainWindow;
        if (win == null) return;
        try
        {
            if (!win.IsVisible) win.Show();
            if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
            win.ShowInTaskbar = true;
            win.Activate();
            win.Focus();
            var handle = new WindowInteropHelper(win).Handle;
            if (handle != IntPtr.Zero)
            {
                ShowWindow(handle, 9 /* SW_RESTORE */);
                SetForegroundWindow(handle);
            }
            // Brief Topmost flash guarantees visibility even if Windows
            // refuses the foreground switch from the exiting instance.
            win.Topmost = true;
            win.Topmost = false;
        }
        catch { }
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}

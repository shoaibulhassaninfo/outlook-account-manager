using System;
using System.Windows;

namespace OutlookAccountManager;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            MessageBox.Show("An unexpected error occurred: " + ((Exception)args.ExceptionObject).Message,
                "Outlook Account Manager", MessageBoxButton.OK, MessageBoxImage.Error);
        base.OnStartup(e);
    }
}

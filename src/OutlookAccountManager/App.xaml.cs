using System;
using System.Windows;

namespace OutlookAccountManager;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            System.Windows.MessageBox.Show("An unexpected error occurred: " + ((Exception)args.ExceptionObject).Message,
                "Outlook Account Manager", MessageBoxButton.OK, MessageBoxImage.Error);
        base.OnStartup(e);
    }
}

using System.Windows;
using System.Windows.Threading;

namespace RadoCAD;

public partial class App : Application
{
    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show("Възникна грешка:\n\n" + e.Exception.Message, "RadoCAD",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}

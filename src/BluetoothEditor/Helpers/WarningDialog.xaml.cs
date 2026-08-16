using System.Windows;

namespace BluetoothEditor.Helpers;

public partial class WarningDialog : Window
{
    public bool DontShowAgain => DontShowAgainCheck.IsChecked == true;

    public WarningDialog(string title, string detail)
    {
        InitializeComponent();
        TitleText.Text = title;
        DetailText.Text = detail;
        Owner = System.Windows.Application.Current.MainWindow;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}

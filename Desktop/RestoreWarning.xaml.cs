using System.Windows;

namespace AnyHide.Desktop;

public partial class RestoreWarning : Window
{
    public RestoreWarning() => InitializeComponent();

    private void Retry(object sender, RoutedEventArgs e) => DialogResult = true;
}

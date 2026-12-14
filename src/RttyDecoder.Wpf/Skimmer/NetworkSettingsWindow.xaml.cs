using System.Windows;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>Setari > Network: spoturile pentru logger (serverul telnet), aplicate imediat prin modelul ferestrei.</summary>
public partial class NetworkSettingsWindow : Window
{
    public NetworkSettingsWindow(SkimmerViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

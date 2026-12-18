using System.Windows;

namespace RttyDecoder.Wpf.Settings;

/// <summary>Setari > Statia mea si loggere (si Network... din skimmer): Salveaza aplica, Anuleaza nu schimba nimic.</summary>
public partial class StationSettingsWindow : Window
{
    public StationSettingsWindow(StationSettingsModel model)
    {
        InitializeComponent();
        Model = model;
        DataContext = model;
        Loaded += (_, _) => CallBox.Focus();
    }

    public StationSettingsModel Model { get; }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (Model.Validate() is { } error)
        {
            ErrorText.Text = error;
            return;
        }
        DialogResult = true;
    }
}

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
            // sectiunea stransa cu campul gresit se deschide, ca sa se vada ce trebuie corectat
            if (error.StartsWith("Log4OM", StringComparison.Ordinal)) Log4OmSection.IsExpanded = true;
            if (error.StartsWith("N1MM", StringComparison.Ordinal) || error.StartsWith("Emulatorul", StringComparison.Ordinal)) N1mmSection.IsExpanded = true;
            return;
        }
        DialogResult = true;
    }
}

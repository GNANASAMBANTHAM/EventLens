using System.Globalization;
using System.Windows;
using EventLens.App.Helpers;

namespace EventLens.App.Dialogs;

public partial class CustomTimeRangeDialog : Window
{
    public DateTime StartLocal { get; private set; }
    public DateTime EndLocal { get; private set; }

    public CustomTimeRangeDialog()
    {
        InitializeComponent();
        var now = DateTime.Now;
        var yesterday = now.AddDays(-1);
        StartDatePicker.SelectedDate = yesterday.Date;
        StartTimeBox.Text = yesterday.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        EndDatePicker.SelectedDate = now.Date;
        EndTimeBox.Text = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        Loaded += (_, _) => NativeWindowChrome.ApplyTitleBarTheme(this, ThemeManager.IsDark);
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (StartDatePicker.SelectedDate is null || EndDatePicker.SelectedDate is null)
        {
            MessageBox.Show(this, "Please select both start and end dates.", "Custom Time Window",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!TimeSpan.TryParse(StartTimeBox.Text.Trim(), CultureInfo.InvariantCulture, out var startTs) ||
            !TimeSpan.TryParse(EndTimeBox.Text.Trim(), CultureInfo.InvariantCulture, out var endTs))
        {
            MessageBox.Show(this, "Enter valid times using HH:mm:ss format (for example, 14:30:00).", "Custom Time Window",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        StartLocal = StartDatePicker.SelectedDate.Value.Date + startTs;
        EndLocal = EndDatePicker.SelectedDate.Value.Date + endTs;

        if (EndLocal < StartLocal)
        {
            MessageBox.Show(this, "End time must be after start time.", "Custom Time Window",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DialogResult = true;
    }
}

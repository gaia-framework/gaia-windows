using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightWorkHoursForm : UserControl
{
    public InsightWorkHoursForm(InsightWorkHoursEditor editor)
    {
        InitializeComponent();
        DataContext = editor;
    }

    private void Reset(object sender, RoutedEventArgs args) =>
        ((InsightWorkHoursEditor)DataContext).RestoreDefaults();

    private void PickTime(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: InsightWorkdayRow { Enabled: true } row } button)
            return;

        var start = button.Tag as string == "start";
        var picker = new TimePickerFlyout
        {
            ClockIdentifier = "24HourClock",
            Time = start ? row.Start : row.End
        };
        picker.TimePicked += (_, picked) =>
        {
            if (start)
                row.Start = picked.NewTime;
            else
                row.End = picked.NewTime;
        };
        picker.ShowAt(button);
    }
}

using System;
using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightTimeZonePicker : UserControl
{
    public InsightTimeZonePicker() => InitializeComponent();

    private async void Search(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            return;

        var query = sender.Text;
        var options = await InsightTimeZoneEditor.SearchAsync(query);
        if (IsLoaded && string.Equals(ZoneSearch.Text, query, StringComparison.Ordinal))
            ZoneSearch.ItemsSource = options;
    }

    private void Choose(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string id)
            ZoneSearch.Text = id;
    }
}

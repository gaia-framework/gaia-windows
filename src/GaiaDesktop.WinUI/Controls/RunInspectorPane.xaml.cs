using Gaia.Sdk.Core;
using GaiaDesktop.Shared.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using System;
using System.Text.Json;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace GaiaDesktop.WinUI.Controls;

public sealed partial class RunInspectorPane : UserControl
{
    private RunInspectorViewModel? Inspector => DataContext as RunInspectorViewModel;

    public RunInspectorPane()
    {
        InitializeComponent();
    }

    public void FocusHeader()
    {
        Scroller.ChangeView(null, 0, null, true);
        CloseButton.Focus(FocusState.Programmatic);
    }

    private async void InspectChild(object sender, RoutedEventArgs args)
    {
        if (Inspector is { Valid: true } inspector && sender is Button { Tag: string id })
            await inspector.InspectChildAsync(id);
    }

    private void Copy(object sender, RoutedEventArgs args)
    {
        if (Inspector is not { Valid: true } inspector || sender is not Button { Tag: string text })
            return;

        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            inspector.Announce("Copied to clipboard.");
        }
        catch (Exception)
        {
            inspector.Announce("Couldn’t access the clipboard.");
        }
    }

    private async void Export(object sender, RoutedEventArgs args)
    {
        if (Inspector is not { Valid: true, Snapshot: { } snapshot } inspector)
            return;

        try
        {
            var sample = await inspector.ExportAsync();
            if (sample == null || !IsLoaded || !ReferenceEquals(inspector.Snapshot, snapshot))
                return;

            var picker = new FileSavePicker { SuggestedFileName = "gaia-evaluation-sample" };
            picker.FileTypeChoices.Add("JSON evaluation sample", [".json"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var file = await picker.PickSaveFileAsync();

            if (file == null || !IsLoaded || !inspector.Valid || !ReferenceEquals(inspector.Snapshot, snapshot))
                return;

            await FileIO.WriteTextAsync(file, JsonSerializer.Serialize(sample, GaiaJson.Options));
            if (ReferenceEquals(inspector.Snapshot, snapshot))
                inspector.Announce("Evaluation sample saved.");
        }
        catch (Exception)
        {
            if (ReferenceEquals(inspector.Snapshot, snapshot))
                inspector.Announce("Couldn’t save the sample. Check the destination and try again.");
        }
    }
}

public sealed class FractionConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => new GridLength(value is double fraction && double.IsFinite(fraction) ? Math.Clamp(fraction, 0, 1) : 0, GridUnitType.Star);

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

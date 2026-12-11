using GaiaDesktop.Shared.ViewModels.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace GaiaDesktop.WinUI.Views.Dialogs
{
    public sealed partial class NewImageDialog : ContentDialog, IDisposable
    {
        private readonly CancellationTokenSource _sourceLifetime = new();
        private bool _disposed;
        public NewImageDialogViewModel ViewModel => (NewImageDialogViewModel)DataContext;

        public NewImageDialog()
        {
            this.InitializeComponent();

            this.DataContext =
                App.Current.ServiceHost.Services.GetService<NewImageDialogViewModel>();
            ViewModel.GenerationSucceeded += ViewModel_GenerationSucceeded;
        }

        private async void ContentDialog_Loaded(object sender, RoutedEventArgs e)
        {
            ResizeForm();
            if (XamlRoot != null) XamlRoot.Changed += RootChanged;
            await ViewModel.LoadModels();
        }

        private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => ResizeForm();

        private void ResizeForm()
        {
            if (XamlRoot == null) return;
            FormContent.Width = Math.Clamp(XamlRoot.Size.Width - 96, 200, 480);
            FormScroller.MaxHeight = Math.Clamp(XamlRoot.Size.Height - 200, 120, 480);
        }

        private void ViewModel_GenerationSucceeded(object? sender, EventArgs e)
        {
            Hide();
        }

        private void ContentDialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args) => Dispose();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ViewModel.CancelGeneration();
            if (XamlRoot != null) XamlRoot.Changed -= RootChanged;
            ViewModel.GenerationSucceeded -= ViewModel_GenerationSucceeded;
            _sourceLifetime.Cancel();
            _sourceLifetime.Dispose();
        }

        private async void OperationChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_disposed && DataContext is NewImageDialogViewModel model && ((ComboBox)sender).SelectedItem is string operation
                && operation != "Generate image" && model.SourceImages.Count == 0)
                await model.LoadSourceImagesAsync(_sourceLifetime.Token);
        }

        private async void MoreSources(object sender, RoutedEventArgs e)
        {
            if (_disposed) return;
            var button = (Button)sender;
            button.IsEnabled = false;
            try { await ViewModel.LoadSourceImagesAsync(_sourceLifetime.Token); }
            finally { button.IsEnabled = true; }
        }

        private void CancelGeneration_Click(object sender, RoutedEventArgs e) => ViewModel.CancelGeneration();

        private void SizeSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DataContext is NewImageDialogViewModel model && SizeComboBox.SelectedItem is string size)
                model.Size = size;
        }

        private void GenerateClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            // Completion owns closing the dialog; validation and failures stay visible.
            args.Cancel = true;
            if (SizeComboBox.IsEditable) ViewModel.Size = SizeComboBox.Text;
            if (!ViewModel.IsGenerating && ViewModel.GenerateImageCommand.CanExecute(null))
                ViewModel.GenerateImageCommand.Execute(null);
        }
    }
}

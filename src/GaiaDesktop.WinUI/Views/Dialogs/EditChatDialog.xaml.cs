using Gaia.Sdk.Projects;
using Microsoft.Extensions.DependencyInjection;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    public sealed partial class EditChatDialog : ContentDialog
    {
        public EditChatDialog()
        {
            this.InitializeComponent();
        }

        public EditChatDialogViewModel ViewModel => (EditChatDialogViewModel)DataContext;

        private async void ContentDialog_Loaded(object sender, RoutedEventArgs e)
        {
            var projects = App.Current.ServiceHost.Services.GetRequiredService<ProjectsClient>();
            var memory = App.Current.ServiceHost.Services.GetRequiredService<GaiaDesktop.Shared.Services.Memories.IMemoryService>();
            await System.Threading.Tasks.Task.WhenAll(ViewModel.RefreshModelsAsync(), ViewModel.LoadProjectNameAsync(projects),
                ViewModel.LoadDraftDefaultsAsync(memory));
        }

    }
}

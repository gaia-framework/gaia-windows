using Gaia.Sdk.Projects;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using Microsoft.Extensions.DependencyInjection;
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
    public sealed partial class NewChatDialog : ContentDialog
    {
        public NewChatDialogViewModel ViewModel => (NewChatDialogViewModel)DataContext;

        public NewChatDialog()
        {
            this.InitializeComponent();
            ChatTypeRadioButtons.SelectedIndex = 0;

            this.DataContext =
                 App.Current.ServiceHost.Services.GetService<NewChatDialogViewModel>();
        }

        private async void Create_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            var deferral = args.GetDeferral();
            try { args.Cancel = !await ViewModel.CreateChat(); }
            finally { deferral.Complete(); }
        }

        private async void ContentDialog_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= ContentDialog_Loaded;
            var projects = App.Current.ServiceHost.Services.GetRequiredService<ProjectsClient>();
            var memory = App.Current.ServiceHost.Services.GetRequiredService<GaiaDesktop.Shared.Services.Memories.IMemoryService>();
            await System.Threading.Tasks.Task.WhenAll(ViewModel.RefreshModelsAsync(), ViewModel.LoadProjectsAsync(projects),
                ViewModel.LoadChatDefaultAsync(memory));
        }
    }
}

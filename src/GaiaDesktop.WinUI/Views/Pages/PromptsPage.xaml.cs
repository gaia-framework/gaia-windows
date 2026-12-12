using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Views.Dialogs;
using GaiaDesktop.Shared.Models.Prompts.Api;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class PromptsPage : Page
    {
        public PromptsPage()
        {
            InitializeComponent();

            DataContext =
                App.Current.ServiceHost.Services.GetService<PromptsPageViewModel>();
        }

        public PromptsPageViewModel ViewModel => (PromptsPageViewModel)DataContext;

        private async void AddPrompt_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new CreateEditPromptDialog
                {
                    XamlRoot = this.XamlRoot,
                    RequestedTheme = ActualTheme,
                };

                dlg.LoadForCreate();

                var result = await dlg.ShowAsync();
                if (result == ContentDialogResult.Primary && dlg.ResultDraft != null)
                {
                    await ViewModel.CreatePromptAsync(dlg.ResultDraft);
                }
            }
            catch (Exception ex)
            {
                // Keep behavior consistent: let VM log/notify where possible
                // If you prefer, you can inject ILogger here, but staying minimal.
                System.Diagnostics.Debug.WriteLine(ex);
            }
        }

        private async void EditPrompt_Click(object sender, RoutedEventArgs e)
        {
            var target = ViewModel.SelectedPrompt;
            if (target == null)
            {
                ViewModel.NotifySelectPrompt("edit");
                return;
            }

            try
            {
                var dlg = new CreateEditPromptDialog
                {
                    XamlRoot = this.XamlRoot,
                    RequestedTheme = ActualTheme,
                };

                dlg.LoadForEdit(
                    target.Name,
                    target.Description,
                    target.ContentPieces);

                var result = await dlg.ShowAsync();
                if (result == ContentDialogResult.Primary && dlg.ResultDraft != null)
                {
                    await ViewModel.UpdatePromptAsync(target, dlg.ResultDraft);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
            }
        }

        private async void DeletePrompt_Click(object sender, RoutedEventArgs e)
        {
            var target = ViewModel.SelectedPrompt;
            if (target == null)
            {
                ViewModel.NotifySelectPrompt("delete");
                return;
            }

            var confirm = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                RequestedTheme = ActualTheme,
                Title = "Delete prompt?",
                Content = "This prompt will be permanently deleted.",
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };

            var result = await confirm.ShowAsync();
            if (result != ContentDialogResult.Primary)
                return;

            await ViewModel.DeletePromptAsync(target);
        }

        private async void StartChat_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.CommandParameter is not string promptId)
                return;

            // Find the prompt from the collection by Id (no direct type dependency required here)
            var prompt = ViewModel.Prompts.FirstOrDefault(p => p.Id == promptId);
            if (prompt == null)
                return;

            IReadOnlyDictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);
            if (PromptTemplate.ExtractVariables(prompt.ContentPieces).Count > 0)
            {
                var dialog = new FillPromptVariablesDialog
                {
                    XamlRoot = XamlRoot,
                    RequestedTheme = ActualTheme,
                };
                dialog.Load(prompt.Name, prompt.ContentPieces);

                var result = await dialog.ShowAsync();
                if (result != ContentDialogResult.Primary)
                    return;

                values = dialog.ResultValues;
            }

            await ViewModel.StartChatFromPromptAsync(prompt, values);
        }
    }
}

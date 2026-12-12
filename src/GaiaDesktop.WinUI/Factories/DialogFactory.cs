using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Factories.ViewModels;
using GaiaDesktop.Shared.Factories.Interfaces;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using Gaia.Sdk.Contracts.Dto;
using GaiaDesktop.WinUI.Views.Dialogs;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Models.Dialogs;

namespace GaiaDesktop.WinUI.Factories
{
    public class DialogFactory : IDialogFactory
    {
        private bool _isDialogOpen;
        private readonly IEditChatDialogViewModelFactory _editChatDialogViewModelFactory;
        private readonly IEditAssistantDialogViewModelFactory _editAssistantDialogViewModelFactory;

        public DialogFactory(
            IEditChatDialogViewModelFactory editChatDialogViewModelFactory,
            IEditAssistantDialogViewModelFactory editAssistantDialogViewModelFactory)
        {
            _editChatDialogViewModelFactory = editChatDialogViewModelFactory;
            _editAssistantDialogViewModelFactory = editAssistantDialogViewModelFactory;
        }

        public bool CheckForOpenDialog()
        {
            return _isDialogOpen;
        }

        public async Task ShowDialogAsync<T>(T dialog) where T : class
        {
            if (dialog is ContentDialog contentDialog)
            {
                if (_isDialogOpen)
                    return;

                _isDialogOpen = true;

                contentDialog.XamlRoot = App.MainWindow?.Content.XamlRoot;

                await contentDialog.ShowAsync();

                _isDialogOpen = false;
            }
        }

        public async Task<bool> ShowDeleteDialogAsync(DeleteConfirmationRequest request)
        {
            if (_isDialogOpen) return false;
            var errorText = new TextBlock { TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap, Visibility = Microsoft.UI.Xaml.Visibility.Collapsed };
            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(new TextBlock { Text = request.Message, TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap });
            content.Children.Add(errorText);
            ContentDialog deleteDialog = new ContentDialog
            {
                Title = request.Title,
                Content = content,
                PrimaryButtonText = request.ConfirmButtonText,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = App.MainWindow?.Content.XamlRoot
            };

            var busy = false;
            deleteDialog.Closing += (_, args) => { if (busy) args.Cancel = true; };
            deleteDialog.PrimaryButtonClick += async (_, args) =>
            {
                if (request.ConfirmAsync == null) return;
                if (busy) { args.Cancel = true; return; }
                var deferral = args.GetDeferral();
                busy = true;
                deleteDialog.IsPrimaryButtonEnabled = false;
                errorText.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
                try
                {
                    var error = await request.ConfirmAsync();
                    args.Cancel = error != null;
                    if (error != null) { errorText.Text = error; errorText.Visibility = Microsoft.UI.Xaml.Visibility.Visible; }
                }
                catch
                {
                    args.Cancel = true;
                    errorText.Text = "The operation could not be confirmed. Please try again.";
                    errorText.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
                }
                finally
                {
                    busy = false;
                    deleteDialog.IsPrimaryButtonEnabled = true;
                    deferral.Complete();
                }
            };
            _isDialogOpen = true;
            try { return await deleteDialog.ShowAsync() == ContentDialogResult.Primary; }
            finally { _isDialogOpen = false; }
        }

        private static ElementTheme WindowTheme =>
            App.MainWindow?.Content is FrameworkElement owner ? owner.ActualTheme : ElementTheme.Default;

        public async Task ShowCreateAssistantDialogAsync()
        {
            var dialog = new CreateAssistantDialog
            {
                XamlRoot = App.MainWindow?.Content.XamlRoot,
                RequestedTheme = WindowTheme
            };
            await dialog.ShowAsync();
        }

        public async Task ShowNewChatDialogAsync()
        {
            var dialog = new NewChatDialog
            {
                XamlRoot = App.MainWindow?.Content.XamlRoot,
                RequestedTheme = WindowTheme
            };
            await dialog.ShowAsync();
        }

        public async Task<Assistant?> ShowEditAssistantDialogAsync(Assistant assistant)
        {
            var viewModel = await _editAssistantDialogViewModelFactory.CreateAsync(assistant);

            var root = App.MainWindow?.Content.XamlRoot;
            if (root is null) return null;
            while (true)
            {
                var dialog = new EditAssistantDialog
                {
                    DataContext = viewModel,
                    XamlRoot = root,
                    RequestedTheme = WindowTheme
                };

                var result = await dialog.ShowAsync();
                if (!dialog.IdentityRequested)
                    return result == ContentDialogResult.Primary ? viewModel.CurrentAssistant : null;

                if (!await GaiaDesktop.WinUI.Views.Pages.IdentityPageVisit.OpenFromEditorAsync(assistant.Id, assistant.Name))
                    return null;
            }
        }

        public async Task<ConversationDto?> ShowEditChatDialogAsync(ConversationDto conversation)
        {
            var viewModel = string.IsNullOrWhiteSpace(conversation.Id)
                ? await _editChatDialogViewModelFactory.Create(conversation)
                : await _editChatDialogViewModelFactory.Create(conversation.Id);

            var dialog = new EditChatDialog
            {
                DataContext = viewModel,
                XamlRoot = App.MainWindow?.Content.XamlRoot,
                RequestedTheme = WindowTheme
            };

            ContentDialogResult result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary) return null;

            viewModel.SaveModelOptions();
            return viewModel.CurrentChat;
        }

        public async Task ShowAssistantHelpDialog()
        {
            var dialog = new AssistantHelpDialog
            {
                XamlRoot = App.MainWindow?.Content.XamlRoot,
                RequestedTheme = WindowTheme
            };
            await dialog.ShowAsync();
        }

        public async Task ShowChatHelpDialog()
        {
            var dialog = new ChatHelpDialog
            {
                XamlRoot = App.MainWindow?.Content.XamlRoot,
                RequestedTheme = WindowTheme
            };
            await dialog.ShowAsync();
        }

        public async Task ShowGenerateImageDialogAsync()
        {
            using var dialog = new NewImageDialog
            {
                XamlRoot = App.MainWindow?.Content.XamlRoot
            };
            await dialog.ShowAsync();
        }

    }
}

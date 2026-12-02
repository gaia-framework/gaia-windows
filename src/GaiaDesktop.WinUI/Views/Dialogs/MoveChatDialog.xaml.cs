using Gaia.Sdk.Projects;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Linq;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class MoveChatDialog : ContentDialog
{
    private readonly ChatsPageViewModel _page;
    private readonly ConversationViewModel _chat;

    public MoveChatDialog(ChatsPageViewModel page, ConversationViewModel chat)
    {
        InitializeComponent();
        _page = page;
        _chat = chat;
        ChatTitle.Text = chat.Title;
        ShowCurrentProject(chat.IsProjectChat ? chat.ListSubtitle : "No project");
    }

    private void ShowCurrentProject(string name) => CurrentProject.Text = $"Current project: {name}";

    private async void Dialog_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= Dialog_Loaded;
        try
        {
            var projects = await _page.ListMoveProjectsAsync();
            if (!IsLoaded) return;
            if (_chat.IsProjectChat)
            {
                var current = projects.FirstOrDefault(p => p.Id == _chat.ProjectId);
                ShowCurrentProject(current?.Name ?? "Project name unavailable");
                Destination.Items.Add(new ComboBoxItem { Content = "No project (standalone)" });
            }
            foreach (var project in projects.Where(p => p.Id != _chat.ProjectId).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
                Destination.Items.Add(new ComboBoxItem { Content = project.Name, Tag = project });
            Destination.IsEnabled = Destination.Items.Count > 0;
            if (!Destination.IsEnabled)
                ShowStatus("Create a project first to move this chat into it.", InfoBarSeverity.Informational);
        }
        catch (Exception)
        {
            if (IsLoaded) ShowStatus("Projects could not be loaded. Close this dialog and try again.", InfoBarSeverity.Error);
        }
    }

    private void Destination_Changed(object sender, SelectionChangedEventArgs e)
    {
        IsPrimaryButtonEnabled = Destination.SelectedItem is ComboBoxItem option && (option.Tag as GaiaProject)?.Id != _chat.ProjectId;
    }

    private async void Move_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (Destination.SelectedItem is not ComboBoxItem option) { args.Cancel = true; return; }
        var deferral = args.GetDeferral();
        try
        {
            await _page.MoveChatAsync(_chat, option.Tag as GaiaProject);
        }
        catch (Exception)
        {
            args.Cancel = true;
            ShowStatus("Could not confirm the move. Check your connection or reopen the dialog to refresh projects.", InfoBarSeverity.Error);
        }
        finally { deferral.Complete(); }
    }

    private void ShowStatus(string message, InfoBarSeverity severity)
    {
        Status.Severity = severity;
        Status.Message = message;
        Status.IsOpen = true;
    }
}

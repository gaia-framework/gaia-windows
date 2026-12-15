using System;
using System.Collections.Generic;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

internal sealed record IdentityPageVisit(string? AssistantId, string Name, string? ProjectId)
{
    internal string Section = "Overview";
    internal string? Scope = ProjectId;
    internal string? ProfileProject = ProjectId;
    internal string? Query, Kind, Author, Status;
    internal DateTimeOffset? From, Through;
    internal int Rows, Changes;
    internal double ListOffset, DetailOffset;
    internal IdentityEntryRef? Selected;

    internal string? Draft;
    internal readonly Stack<IdentityEntryRef> Parents = new();

    internal static void Open(string? assistantId = null, string name = "GAIA", string? projectId = null) =>
        App.Current.ServiceHost.Services.GetRequiredService<INavigationService>()
            .NavigateTo(NavigationPageKeys.IdentityPage, new IdentityPageVisit(assistantId, name, projectId));

    internal static async Task<bool> OpenFromEditorAsync(string assistantId, string name)
    {
        var navigation = App.Current.ServiceHost.Services.GetRequiredService<INavigationService>();
        if (navigation.MainFrame is not Frame frame || frame.Content is not Page origin) return false;
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var visit = new IdentityPageVisit(assistantId, name, null);
        var originalDepth = frame.BackStackDepth;
        void Navigated(object sender, NavigationEventArgs args)
        {
            if (frame.BackStackDepth > originalDepth) return;
            completion.TrySetResult(args.NavigationMode == NavigationMode.Back && args.SourcePageType == origin.GetType());
        }
        void Unloaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs args) => completion.TrySetResult(false);
        frame.Navigated += Navigated;
        frame.Unloaded += Unloaded;
        try
        {
            if (!frame.Navigate(typeof(IdentityPage), visit)) return false;
            return await completion.Task;
        }
        finally
        {
            frame.Navigated -= Navigated;
            frame.Unloaded -= Unloaded;
        }
    }
}

internal enum IdentityDetailSection { Entry, Evidence, Revisions }

internal sealed record IdentityEntryRef(string Id, int Revision, DateTimeOffset RecordedAt, IdentityDetailSection Section, double ScrollOffset);

internal sealed record IdentitySourceTarget(ConversationDto Conversation, string MessageId, bool FromInsights = false);

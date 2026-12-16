using System;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ActivityPage
{
    private bool previewing;

    private async void Replan(object sender, RoutedEventArgs args)
    {
        if (vm.Selected?.Assignment is { } plan && vm.Revision(plan) is { } draft)
            await ComposeAsync(draft);
    }

    private async void UsePlan(object sender, RoutedEventArgs args)
    {
        if (vm.Selected?.Assignment is not { } plan || !vm.CanShare)
            return;

        var selection = await vm.SelectPlanAsync(plan, token);
        if (await PreviewAsync(selection) is not { } source)
            return;

        await ComposeAsync(new(source.Objective ?? "", string.Join(Environment.NewLine, source.Steps), "track",
            vm.Resolve(plan.ProjectId, plan.AssistantId), null, DestinationLocked: true));
    }

    private async Task<ActivityReference?> PreviewAsync(ActivitySelection? selection)
    {
        if (selection == null || disposed)
            return null;

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Note(selection.Title, true));
        panel.Children.Add(Note("Add this reference to an editable draft in the same destination. Permissions and approvals stay separate."));
        panel.Children.Add(Note($"Available until {selection.ExpiresAt.LocalDateTime:T}."));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (vm.Now >= selection.ExpiresAt)
                dialog?.Hide();
        };

        previewing = true;
        timer.Start();
        bool accepted;
        try
        {
            accepted = await ShowAsync("Review source", panel, "Use in draft", "Cancel");
        }
        finally
        {
            timer.Stop();
            previewing = false;
        }

        if (accepted)
            return await vm.ResolveAsync(selection, token);

        await vm.ClearSelectionAsync();
        return null;
    }
}

using System;
using System.Linq;
using System.Threading;
using GaiaDesktop.Shared.ViewModels.Activity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ActivityPage
{
    private StackPanel AppointmentPicker(ComboBox destination, TextBox steps, CancellationToken lifetimeToken)
    {
        var panel = new StackPanel { Spacing = 6 };
        var load = new Button { Content = "Choose appointment" };
        var status = Note("");
        var options = new ComboBox
        {
            Header = "Next seven days",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            DisplayMemberPath = nameof(AppointmentChoice.Display),
            PlaceholderText = "Choose an appointment"
        };
        var add = new Button { Content = "Add calendar check" };
        panel.Children.Add(load);
        panel.Children.Add(status);
        panel.Children.Add(options);
        panel.Children.Add(add);
        var generation = 0;

        void Reset()
        {
            generation++;
            panel.Visibility = Show(destination.SelectedItem is ActivityDestination { ProjectId: null, AssistantId: null });
            load.IsEnabled = true;
            status.Visibility = Visibility.Collapsed;
            options.ItemsSource = null;
            options.Visibility = Visibility.Collapsed;
            add.Visibility = Visibility.Collapsed;
        }

        Reset();
        destination.SelectionChanged += (_, _) => Reset();
        options.SelectionChanged += (_, _) => add.IsEnabled = options.SelectedItem is AppointmentChoice;
        load.Click += async (_, _) =>
        {
            if (destination.SelectedItem is not ActivityDestination personal)
                return;

            Reset();
            var request = generation;
            load.IsEnabled = false;
            status.Visibility = Visibility.Visible;
            status.Text = "Looking for upcoming appointments…";
            var result = await vm.AppointmentsAsync(personal, lifetimeToken);
            if (lifetimeToken.IsCancellationRequested || !vm.Current || request != generation)
                return;

            load.IsEnabled = true;
            status.Text = result.Note;
            options.ItemsSource = result.Options;
            options.Visibility = Show(result.Options.Count > 0);
            add.Visibility = options.Visibility;
            add.IsEnabled = false;
            status.StartBringIntoView();
        };
        add.Click += (_, _) =>
        {
            if (options.SelectedItem is not AppointmentChoice appointment ||
                destination.SelectedItem is not ActivityDestination { ProjectId: null, AssistantId: null })
                return;

            var lines = steps.Text.Split(['\r', '\n'], StringSplitOptions.TrimEntries);
            if (!lines.Contains(appointment.Label, StringComparer.Ordinal))
                steps.Text = string.Join(Environment.NewLine, lines.Where(line => line.Length > 0).Append(appointment.Label));

            Reset();
            status.Text = "Calendar check added. Put it before any action that depends on it.";
            status.Visibility = Visibility.Visible;
        };
        return panel;
    }

    private static Expander PatchDetails(string patch)
    {
        var files = patch.Split('\n').Count(line => line.StartsWith("+++ b/", StringComparison.Ordinal));
        var diff = Note(patch);
        diff.FontFamily = new FontFamily("Consolas");
        return new Expander
        {
            Header = files switch { 0 => "Review patch", 1 => "Review patch · 1 file", _ => $"Review patch · {files} files" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = diff
        };
    }

    private async void ReviewPatch(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ActivityEvidence evidence } ||
            await vm.ReadPatchAsync(evidence, token) is not { } patch || disposed)
            return;

        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(Note(evidence.Title, true));
        content.Children.Add(Note("Select text to copy or save a patch file. Saving a file does not change the repository."));
        var diff = Note(patch);
        diff.FontFamily = new FontFamily("Consolas");
        content.Children.Add(diff);
        var reuse = false;
        var draft = vm.PatchDraft(evidence);
        if (draft != null)
            content.Children.Add(Note("Use this patch to draft a branch change. Review the branch name and approve the change separately."));

        if (!await ShowAsync("Review private patch", content, "Save patch…",
            edit: draft == null ? null : () => reuse = true, secondary: "Use in new plan"))
        {
            if (reuse && draft != null && await vm.ReadPatchAsync(evidence, token) == patch)
                await ComposeAsync(draft);

            return;
        }

        try
        {
            var picker = new FileSavePicker { SuggestedFileName = "gaia-dependency" };
            picker.FileTypeChoices.Add("Unified diff", [".patch"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var file = await picker.PickSaveFileAsync();
            if (file != null && !disposed && await vm.ReadPatchAsync(evidence, token) == patch && vm.Current)
                await FileIO.WriteTextAsync(file, patch);
        }
        catch (Exception)
        {
            await ShowAsync("Couldn’t save patch", Note("Check access to the destination, then try again."));
        }
    }

    private async void EditLimits(object sender, RoutedEventArgs args)
    {
        if (!vm.CanSetPolicy || vm.Capabilities is not { DailyChangeLimit: { } maximum } reviewed)
            return;

        var panel = new StackPanel { Spacing = 12 };
        var effective = Math.Min(maximum, reviewed.OwnerDailyLimit ?? maximum);
        panel.Children.Add(Note($"Daily changes · {reviewed.DailyChangesUsed} of {effective} used", true));
        panel.Children.Add(Note($"Your server allows up to {maximum} changes per day. Usage resets at midnight UTC."));
        var custom = new CheckBox { Content = "Set a personal limit", IsChecked = reviewed.OwnerDailyLimit != null };
        var allowance = new NumberBox
        {
            Header = "Changes per day",
            Minimum = 0,
            Maximum = maximum,
            Value = effective,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            IsEnabled = custom.IsChecked == true
        };
        custom.Click += (_, _) => allowance.IsEnabled = custom.IsChecked == true;
        panel.Children.Add(custom);
        panel.Children.Add(allowance);
        panel.Children.Add(Note("A limit of zero blocks new changes. Checks continue."));
        var context = new ToggleSwitch
        {
            Header = "Selected context and handoff codes",
            IsOn = reviewed.ContextAllowed ?? reviewed.Context,
            IsEnabled = reviewed.ContextAvailable == true
        };
        panel.Children.Add(context);
        panel.Children.Add(Note(context.IsEnabled
            ? "Allow one-time references and handoffs between your signed-in devices."
            : "Sharing is disabled by this server."));
        panel.Children.Add(Note("Changing these settings cancels pending reminder and release permissions."));
        AddMetrics(panel, reviewed.Metrics);
        var error = Note("");
        panel.Children.Add(error);

        bool Valid()
        {
            if (custom.IsChecked != true || double.IsInteger(allowance.Value) && allowance.Value >= 0 && allowance.Value <= maximum)
                return true;

            error.Text = $"Enter a whole number from 0 to {maximum}.";
            return false;
        }

        if (!await ShowAsync("Limits and sharing", panel, "Save", "Cancel", Valid))
            return;

        int? limit = custom.IsChecked == true ? (int)allowance.Value : null;
        bool? allowContext = context.IsEnabled ? context.IsOn : null;
        if (limit == reviewed.OwnerDailyLimit && (allowContext == null || allowContext == reviewed.ContextAllowed))
            return;

        await vm.SetPolicyAsync(reviewed, limit, allowContext, token);
        Render();
        updates?.InvalidateActivity();
    }
}

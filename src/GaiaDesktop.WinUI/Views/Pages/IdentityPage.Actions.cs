using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Identity;
using GaiaDesktop.Shared.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class IdentityPage
{
    private void OnEdit(object sender, RoutedEventArgs e)
    {
        Correction.Text = _selected?.Content ?? string.Empty;
        Editor.Visibility = Visibility.Visible;
        Correction.Focus(FocusState.Programmatic);
    }

    private async Task UpdateSelectedAsync(IdentityJournalChange change)
    {
        if (_selected is null) return;
        var original = _selected.Entry;
        await ViewModel.ChangeAsync(original, change, _token);
        var updated = ViewModel.Entries.Concat(ViewModel.Profile).FirstOrDefault(row => row.Entry.Id == original.Id);
        if (updated is null) ShowList();
        else if (updated.Entry.Revision != original.Revision) ShowEntry(updated);
        SyncState();
    }

    private async void OnSaveCorrection(object sender, RoutedEventArgs e)
    {
        if (_selected is null || string.IsNullOrWhiteSpace(Correction.Text)) return;
        await UpdateSelectedAsync(new(_selected.Entry.Revision, Content: Correction.Text.Trim()));
    }

    private async void OnPin(object sender, RoutedEventArgs e)
    {
        if (_selected is not null) await UpdateSelectedAsync(new(_selected.Entry.Revision, Pinned: !_selected.Entry.Pinned));
    }

    private async void OnRetire(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } row) return;
        if (row.Entry.Retired) await UpdateSelectedAsync(new(row.Entry.Revision, Retired: false));
        else await PreviewRemovalAsync(ConfirmationAction.Retire, row);
    }

    private async void OnRevisions(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        await ViewModel.LoadRevisionsAsync(_selected.Entry, _token);
        History.ItemsSource = ViewModel.Revisions;
    }

    private async void OnRequestReset(object sender, RoutedEventArgs e) =>
        await PreviewRemovalAsync(ConfirmationAction.Reset, null);

    private async void OnRequestForget(object sender, RoutedEventArgs e)
    {
        if (_selected is { } row) await PreviewRemovalAsync(ConfirmationAction.Forget, row);
    }

    private async Task PreviewRemovalAsync(ConfirmationAction action, IdentityJournalRow? row)
    {
        await ViewModel.LoadImpactAsync(row?.Entry.Id, _token);
        if (_lifetime.IsCancellationRequested || (row is not null && _selected != row) || ViewModel.Impact is not { } impact) return;

        var label = action switch { ConfirmationAction.Reset => "Reset journal", ConfirmationAction.Retire => "Retire entry", _ => "Forget entry" };
        var scope = row is null ? "all locations" : row.Scope;
        var text = row is null ? string.Empty : $"\n\n{row.Content}";
        var effect = action == ConfirmationAction.Retire
            ? "Remove this entry from active use. You can restore it later."
            : "Remove the selected records and their revision histories.";
        var names = impact.AffectedTendencies?.Select(tendency => "• " + tendency.Content).ToArray() ?? [];
        var affected = names.Length == 0 ? string.Empty : "\n\nAffected tendencies\n" + string.Join("\n", names);
        if (impact.AffectedTendenciesTruncated) affected += "\nAdditional tendencies are affected.";
        await ConfirmAsync(action, label, $"{_identityName} · {scope}\n{effect}\n\nSelected entries: {impact.Entries}\nDependent entries: {impact.DerivedEntries}\nShared lessons affected: {impact.SharedLessons}{affected}{text}");
    }

    private async void OnRequestShare(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } row) return;
        await ConfirmAsync(ConfirmationAction.Share, "Share with GAIA",
            $"Share this lesson from {_identityName} with your GAIA in {row.Scope}?\n\n{row.Content}");
    }

    private async Task ConfirmAsync(ConfirmationAction action, string label, string description)
    {
        if (_confirming || _token.IsCancellationRequested) return;
        _confirming = true;
        var entry = _selected?.Entry;
        try
        {
            _confirmation = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = label,
                PrimaryButtonText = label,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                Content = new ScrollViewer
                {
                    MaxHeight = Math.Max(120, Math.Min(420, XamlRoot.Size.Height - 200)),
                    Content = new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Margin = new Thickness(0, 0, 28, 0) }
                }
            };
            if (await _confirmation.ShowAsync() != ContentDialogResult.Primary || _token.IsCancellationRequested) return;
            switch (action)
            {
                case ConfirmationAction.Retire when entry is not null: await ViewModel.ChangeAsync(entry, new(entry.Revision, Retired: true), _token); break;
                case ConfirmationAction.Reset: await ViewModel.ResetAsync(_token); break;
                case ConfirmationAction.Forget when entry is not null: await ViewModel.ForgetAsync(entry, _token); break;
                case ConfirmationAction.Share when entry is not null: await ViewModel.ShareLessonAsync(entry, _token); break;
            }
            if (!_token.IsCancellationRequested) { ShowList(); SyncState(); }
        }
        finally { _confirmation = null; _confirming = false; }
    }
}

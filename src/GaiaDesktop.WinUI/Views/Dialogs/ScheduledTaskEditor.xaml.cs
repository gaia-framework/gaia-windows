using Gaia.Sdk.Contracts.Models.Conversations;
using Gaia.Sdk.Contracts.Models.Model;
using Gaia.Sdk.Contracts.Models.Tasks;
using GaiaDesktop.Shared.Models.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class ScheduledTaskEditor : ContentDialog
{
    private ScheduledTaskDraft _draft = new();
    private Func<ScheduledTaskDraft, Task>? _save;
    private bool _saving;
    private bool _ready;

    public ScheduledTaskEditor()
    {
        InitializeComponent();
    }

    public void Configure(ScheduledTask? task, IReadOnlyList<Conversation> conversations, IReadOnlyList<ModelInfo> models,
        Func<ScheduledTaskDraft, Task> save)
    {
        _draft = task is null ? new ScheduledTaskDraft() : ScheduledTaskDraft.FromTask(task);
        _save = save;
        Title = task is null ? "New scheduled task" : "Edit task";
        PrimaryButtonText = task is null ? "Schedule task" : "Save changes";
        KindInput.SelectedIndex = _draft.Kind == "run" ? 1 : 0;
        KindInput.IsEnabled = task is null;
        TextInput.Text = _draft.Text;
        RepeatInput.SelectedItem = RepeatInput.Items.OfType<ComboBoxItem>().First(item => (string)item.Tag == _draft.Repeat);
        DateInput.Date = new DateTimeOffset(_draft.LocalDateTime.Date);
        TimeInput.Time = _draft.LocalDateTime.TimeOfDay;
        WeekdayInput.SelectedIndex = _draft.Weekday;
        CronInput.Text = _draft.Cron;
        TimezoneInput.Text = _draft.Timezone;
        DestinationInput.SelectedIndex = _draft.ExistingConversation ? 1 : 0;
        DestinationInput.IsEnabled = task is null;
        ConversationInput.IsEnabled = task is null;

        var choices = conversations.ToList();
        if (!string.IsNullOrEmpty(_draft.ConversationId) && choices.All(item => item.Id != _draft.ConversationId))
            choices.Add(new Conversation { Id = _draft.ConversationId, Title = "Original conversation" });
        ConversationInput.ItemsSource = choices;
        ConversationInput.SelectedValue = _draft.ConversationId;

        var modelChoices = models.ToList();
        modelChoices.Insert(0, new ModelInfo { Id = string.Empty, DisplayName = "Conversation / server default" });
        if (modelChoices.All(item => item.Id != _draft.Model))
            modelChoices.Add(new ModelInfo { Id = _draft.Model, DisplayName = $"{_draft.Model} (saved model)" });
        ModelInput.ItemsSource = modelChoices;
        ModelInput.SelectedValue = _draft.Model;
        _ready = true;
        UpdateFields();
    }

    private void Fields_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (_ready) UpdateFields();
    }

    private void UpdateFields()
    {
        var repeat = (string)((ComboBoxItem)RepeatInput.SelectedItem).Tag;
        DateInput.Visibility = repeat == "once" ? Visibility.Visible : Visibility.Collapsed;
        TimeInput.Visibility = repeat == "custom" ? Visibility.Collapsed : Visibility.Visible;
        WeekdayInput.Visibility = repeat == "weekly" ? Visibility.Visible : Visibility.Collapsed;
        CronInput.Visibility = repeat == "custom" ? Visibility.Visible : Visibility.Collapsed;
        ConversationInput.Visibility = DestinationInput.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        Advanced.Visibility = KindInput.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        KindHelp.Text = KindInput.SelectedIndex == 1
            ? "GAIA carries out instructions later. AI usage and normal approvals apply."
            : "Deliver your message at the scheduled time. No AI generation.";
        if (!DestinationInput.IsEnabled)
            DestinationHelp.Text = "Existing tasks keep their destination and delivery channels.";
        else if (DestinationInput.SelectedIndex == 0)
            DestinationHelp.Text = "GAIA creates a separate conversation when this task first runs.";
        else
            DestinationHelp.Text = "Choose the conversation where the task should deliver its results.";
    }

    private async void Save_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (_saving || _save is null) return;
        var deferral = args.GetDeferral();
        SetSaving(true);
        ErrorBar.IsOpen = false;

        try
        {
            ReadFields();
            await _save(_draft);
            args.Cancel = false;
        }
        catch (OperationCanceledException)
        {
            ErrorBar.Message = "Request cancelled. Check Tasks before submitting again.";
            ErrorBar.IsOpen = true;
        }
        catch (Exception error)
        {
            ErrorBar.Message = error is InvalidOperationException ? error.Message
                : $"{error.Message} If the connection failed, check Tasks before submitting again.";
            ErrorBar.IsOpen = true;
        }
        finally
        {
            SetSaving(false);
            deferral.Complete();
        }
    }

    private void ReadFields()
    {
        _draft.Kind = KindInput.SelectedIndex == 1 ? "run" : "message";
        _draft.Text = TextInput.Text;
        _draft.Repeat = (string)((ComboBoxItem)RepeatInput.SelectedItem).Tag;
        if (_draft.Repeat == "once" && DateInput.Date is null) throw new InvalidOperationException("Choose a date.");
        _draft.LocalDateTime = (DateInput.Date?.Date ?? DateTime.Today) + TimeInput.Time;
        _draft.Weekday = WeekdayInput.SelectedIndex;
        _draft.Cron = CronInput.Text;
        _draft.Timezone = TimezoneInput.Text.Trim();
        _draft.ExistingConversation = DestinationInput.SelectedIndex == 1;
        _draft.ConversationId = ConversationInput.SelectedValue as string ?? string.Empty;
        _draft.Model = ModelInput.SelectedValue as string ?? string.Empty;
    }

    private void SetSaving(bool saving)
    {
        _saving = saving;
        Fields.IsEnabled = !saving;
        IsPrimaryButtonEnabled = !saving;
        IsSecondaryButtonEnabled = !saving;
        SavingRing.IsActive = saving;
        SavingRing.Visibility = saving ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Dialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (_saving) args.Cancel = true;
    }

    public void Dismiss()
    {
        _saving = false;
        Hide();
    }
}

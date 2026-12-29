using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Services.Chat;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Core;

namespace GaiaDesktop.WinUI.Controls;

public sealed partial class InteractiveAnswerView
{
    private static T Service<T>() where T : notnull => App.Current.ServiceHost.Services.GetRequiredService<T>();

    private Expander Review(AnswerNode node)
    {
        // Only the original literal selects the reminder flow. Interpolation is display data.
        bool reminders = node.Value == "create_tasks";
        var panel = Stack();
        var review = new Expander
        {
            Header = reminders ? "Review reminders" : "Review message",
            HorizontalAlignment = HorizontalAlignment.Stretch, Content = panel
        };
        var current = node;
        Watch(node, n =>
        {
            current = n;
            if (!reminders) review.IsExpanded = false;
        });
        review.Expanding += (_, _) =>
        {
            if (reminders && panel.Children.Count > 0) return;
            panel.Children.Clear();
            if (!Active)
            {
                panel.Children.Add(Text("Open the original conversation to use this action."));
                return;
            }

            if (reminders)
            {
                panel.Children.Add(Text("Each reminder sends one message in a dedicated conversation. No AI task will run."));
                foreach (var item in current.Items) panel.Children.Add(Reminder(ItemText(item)));
                return;
            }

            var draft = new TextBox
            {
                Text = string.Join("\n", new[] { current.Value }.Concat(current.Items.Select(ItemText))).Trim(),
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Header = "Suggested message"
            };
            var feedback = Feedback("Review and send it yourself in chat.");
            panel.Children.Add(draft);
            panel.Children.Add(feedback);
            panel.Children.Add(Button("Add to composer", () =>
            {
                feedback.Text = Active && chat!.AddSuggestedMessage(Model, draft.Text)
                    ? "Added to your draft." : "Check the message and finish any existing draft or attachments first.";
            }));
        };
        return review;
    }

    private Border Reminder(string initial)
    {
        var panel = Stack();
        var fields = Stack();
        var input = new TextBox { Header = "Reminder message", Text = initial, TextWrapping = TextWrapping.Wrap };
        var date = new CalendarDatePicker { Header = "Date", MinDate = DateTimeOffset.Now.Date };
        var time = new TimePicker { Header = $"Local time · {TimeZoneInfo.Local.StandardName}" };
        var feedback = Feedback();
        var save = new Button { Content = "Save reminder" };
        fields.Children.Add(input);
        fields.Children.Add(date);
        fields.Children.Add(time);
        fields.Children.Add(save);
        panel.Children.Add(fields);
        panel.Children.Add(feedback);
        save.Click += async (_, _) =>
        {
            if (!save.IsEnabled || !Active) return;
            if (string.IsNullOrWhiteSpace(input.Text) || date.Date is not { } day || time.SelectedTime is not { } clock ||
                day.Date + clock <= DateTime.Now || TimeZoneInfo.Local.IsInvalidTime(day.Date + clock))
            {
                feedback.Text = "Enter a message and choose a future date and time.";
                return;
            }

            foreach (var field in fields.Children.OfType<Microsoft.UI.Xaml.Controls.Control>()) field.IsEnabled = false;
            feedback.Text = "Saving…";
            try
            {
                await Service<AnswerResources>().SaveReminderAsync(input.Text, day.Date + clock);
                feedback.Text = "Reminder saved.";
            }
            catch
            {
                feedback.Text = "Couldn’t confirm the reminder. Check scheduled tasks before trying again.";
            }
        };
        return Card(panel);
    }

    private Expander Connected(AnswerNode node)
    {
        bool library = node.Kind is "media" or "image";
        var body = Stack(8);
        var feedback = Feedback();
        var list = Stack();
        var preview = new ContentControl();
        var actions = Row();
        var panel = new Expander
        {
            Header = node.Kind switch
            {
                "image" => "Choose an image",
                "media" => "Choose media",
                "approvals" => "Show pending chat approvals",
                _ => "Show " + node.Kind
            },
            Content = body, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        CancellationTokenSource? request = null;
        string? cursor = null;
        var more = new Button { Content = "Load more", Visibility = Visibility.Collapsed };
        var reload = new Button { Content = "Refresh" };
        var current = node;

        void Clear()
        {
            timer.Stop();
            request?.Cancel();
            request?.Dispose();
            request = null;
            cursor = null;
            more.Visibility = Visibility.Collapsed;
            list.Children.Clear();
            if (preview.Content is MediaPlayerElement player) player.Source = null;
            preview.Content = null;
        }

        async Task ReadAsync(bool append)
        {
            timer.Stop();
            if (!Active || !panel.IsExpanded) return;
            if (!append) Clear();
            request?.Dispose();
            request = new CancellationTokenSource();
            var token = request.Token;
            reload.IsEnabled = more.IsEnabled = false;
            feedback.Text = "Loading…";
            try
            {
                var page = await Service<AnswerResources>().ReadAsync(node.Kind, cursor, token);
                if (token.IsCancellationRequested || !Active) return;

                foreach (var row in page.Rows)
                {
                    var label = Join(row.Label, row.Status);
                    if (!library && !label.Contains(current.Value.Trim(), StringComparison.CurrentCultureIgnoreCase)) continue;
                    if (row.Source is { } source)
                    {
                        list.Children.Add(Button(label, () =>
                        {
                            if (!Active) return;
                            if (preview.Content is MediaPlayerElement player) player.Source = null;
                            preview.Content = row.Status == "image"
                                ? new Image { MaxHeight = 360, Source = new BitmapImage(source) }
                                : new MediaPlayerElement { Height = 220, AreTransportControlsEnabled = true, AutoPlay = false, Source = MediaSource.CreateFromUri(source) };
                        }));
                    }
                    else if (row.Chat is { } id)
                        list.Children.Add(Button("Review in chat · " + row.Label, () => _ = OpenChatAsync(id, feedback)));
                    else list.Children.Add(Text(label));
                }

                cursor = page.Cursor;
                more.Visibility = Show(!string.IsNullOrEmpty(cursor));
                if (page.Partial)
                    feedback.Text = "Some activity is unavailable.";
                else if (list.Children.Count == 0)
                    feedback.Text = "No matching items.";
                else
                    feedback.Text = "Private to you.";
                if (!append && !library) timer.Start();
            }
            catch (Exception)
            {
                if (!token.IsCancellationRequested) feedback.Text = "Couldn’t load your account data. Try Refresh.";
            }
            finally
            {
                if (!token.IsCancellationRequested) reload.IsEnabled = more.IsEnabled = true;
            }
        }

        Watch(node, resolved => current = resolved);
        more.Click += async (_, _) => await ReadAsync(true);
        reload.Click += async (_, _) => await ReadAsync(false);
        timer.Tick += async (_, _) =>
        {
            if (!panel.IsLoaded || !Active || !panel.IsExpanded)
            {
                Clear();
                return;
            }
            if (panel.XamlRoot?.IsHostVisible == true && panel.ActualHeight > 0) await ReadAsync(false);
        };
        panel.Expanding += (_, _) => _ = DispatcherQueue.TryEnqueue(async () => await ReadAsync(false));
        panel.Collapsed += (_, _) => Clear();
        panel.Unloaded += (_, _) =>
        {
            panel.IsExpanded = false;
            Clear();
        };
        actions.Children.Add(reload);
        actions.Children.Add(more);
        body.Children.Add(feedback);
        body.Children.Add(preview);
        body.Children.Add(list);
        body.Children.Add(actions);
        return panel;
    }

    private async Task OpenChatAsync(string id, TextBlock feedback)
    {
        if (!Active) return;
        try
        {
            var saved = await Service<IConversationService>().GetConversationByIdAsync(id);
            if (saved == null || !Active) return;
            Service<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage, ConversationDto.FromConversation(saved));
        }
        catch
        {
            feedback.Text = "Couldn’t open the conversation.";
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Gaia.Sdk.Projects;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Subagents;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

internal sealed class WorkflowTemplateReview
{
    private const int PageSize = 4;
    private readonly IReadOnlyList<WorkflowTemplateField> fields;
    private readonly StackPanel inputs = new() { Spacing = 12 };
    private readonly ScrollViewer scroll = new() { MaxHeight = 300 };
    private readonly TextBlock progress = Paragraph("");
    private readonly TextBlock error = Paragraph("");
    private readonly Button back = new() { Content = "Back" };
    private readonly string[] values;
    private int offset;

    private readonly WorkflowTeamBindings teams;

    public JsonObject Bindings => teams.Bindings;

    public string? ProjectId => teams.ProjectId;

    public ContentDialog Dialog { get; } = new()
    {
        Title = "Review workflow template",
        CloseButtonText = "Cancel",
        DefaultButton = ContentDialogButton.None,
    };

    public WorkflowTemplateReview(WorkflowTemplatePreview preview, WorkflowTeamBindings teams, IReadOnlyList<GaiaProject> projects)
    {
        this.teams = teams;
        fields = preview.Fields;
        values = new string[fields.Count];
        Array.Fill(values, "");
        inputs.Padding = new Thickness(0, 0, 14, 0);
        scroll.Content = inputs;
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
        AutomationProperties.SetLiveSetting(progress, AutomationLiveSetting.Polite);

        var heading = Paragraph(preview.Name);
        heading.FontSize = 18;
        var body = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                heading,
                Paragraph($"{Count(preview.StepCount, "step")} · {Count(preview.ConnectionCount, "connection")}"),
                Paragraph("This creates a separate draft. Nothing runs or publishes automatically."),
            },
        };

        if (preview.RequiresTeams)
        {
            body.Children.Add(ProjectPicker(projects));
            body.Children.Add(Paragraph("Choose a saved team for each agent step. Changing projects clears all team choices."));
        }

        if (fields.Count > 0)
        {
            body.Children.Add(Paragraph("Use local values. Keep passwords and API keys in your GAIA connections."));
            body.Children.Add(progress);
            body.Children.Add(scroll);
            body.Children.Add(error);
            body.Children.Add(back);
        }

        Dialog.Content = body;
        Dialog.PrimaryButtonClick += Continue;
        back.Click += (_, _) => ShowPage(offset - PageSize);
        ShowPage(0);
    }

    private ComboBox ProjectPicker(IReadOnlyList<GaiaProject> projects)
    {
        var picker = new ComboBox
        {
            Header = "Import into",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            DisplayMemberPath = nameof(TeamProjectOption.Name)
        };
        picker.Items.Add(TeamProjectOption.Personal);
        foreach (var project in projects)
            picker.Items.Add(new TeamProjectOption(project.Id, project.Name));
        picker.SelectedIndex = 0;
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is not TeamProjectOption choice || teams.ProjectId == choice.Id) return;

            teams.ChangeProject(choice.Id);
            ShowPage(0);
        };
        return picker;
    }

    private ComboBox TeamPicker(WorkflowTemplateField field)
    {
        var picker = new ComboBox
        {
            Header = Paragraph(field.Label),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            DisplayMemberPath = nameof(WorkflowTeamSelection.Label),
            ItemsSource = teams.Choices,
            SelectedItem = teams.Selected(field),
            PlaceholderText = teams.Choices.Count == 0 ? "No saved teams for this project" : "Choose a team and revision"
        };
        AutomationProperties.SetName(picker, field.Label);
        // Back skips Continue and rebuilds the page, so retain each choice immediately.
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is WorkflowTeamSelection choice) teams.Choose(field, choice);
        };
        return picker;
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    private static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private void ShowPage(int start)
    {
        offset = start;
        var end = Math.Min(fields.Count, offset + PageSize);
        Dialog.PrimaryButtonText = end < fields.Count ? "Next" : "Create draft";
        back.Visibility = offset > 0 ? Visibility.Visible : Visibility.Collapsed;
        progress.Text = fields.Count > PageSize
            ? $"Replacement values {offset + 1}–{end} of {fields.Count}"
            : Count(fields.Count, "replacement value");
        error.Visibility = Visibility.Collapsed;
        inputs.Children.Clear();

        for (var i = offset; i < end; i++)
        {
            var index = i;
            var field = fields[index];
            if (field.TeamRevisionSlot != null)
            {
                inputs.Children.Add(TeamPicker(field));
                continue;
            }

            var editor = new TextBox
            {
                Header = Paragraph(field.Label),
                PlaceholderText = field.Hint,
                Text = values[index],
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = field.Type != "number",
                MaxHeight = 120,
                IsSpellCheckEnabled = false,
            };
            AutomationProperties.SetName(editor, field.Label);
            editor.TextChanged += (_, _) => values[index] = editor.Text;
            inputs.Children.Add(editor);
        }

        scroll.ChangeView(null, 0, null, true);
    }

    private void Continue(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var end = Math.Min(fields.Count, offset + PageSize);
        for (var i = offset; i < end; i++)
        {
            var field = fields[i];
            try
            {
                if (field.TeamRevisionSlot == null) Bindings[field.Id] = field.Read(values[i]);
                else if (teams.Selected(field) == null)
                    throw new FormatException("Select a saved team. If none are available, change projects or save a team first.");
            }
            catch (FormatException ex)
            {
                args.Cancel = true;
                error.Text = ex.Message;
                error.Visibility = Visibility.Visible;
                var editor = (Control)inputs.Children[i - offset];
                editor.Focus(FocusState.Programmatic);
                editor.StartBringIntoView();
                return;
            }
        }

        if (end == fields.Count) return;

        args.Cancel = true;
        ShowPage(end);
    }
}

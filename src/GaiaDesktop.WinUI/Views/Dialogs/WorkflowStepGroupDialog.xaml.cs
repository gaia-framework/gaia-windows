using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed record WorkflowMemberChoice(string Id, string Name);

public sealed partial class WorkflowStepGroupDialog : ContentDialog
{
    private readonly IReadOnlyList<WorkflowMemberChoice> choices;
    private readonly HashSet<string> members;
    private bool filtering;

    public string Label => GroupName.Text.Trim();
    public IReadOnlySet<string> MemberIds => members;

    public WorkflowStepGroupDialog(bool creating, string label, HashSet<string> selected, IReadOnlyList<WorkflowMemberChoice> choices)
    {
        this.choices = choices;
        members = selected;
        InitializeComponent();
        Title = creating ? "Create step group" : "Edit step group";
        PrimaryButtonText = creating ? "Create group" : "Save group";
        GroupName.Text = label;
        IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(label);
        Filter();
    }

    private void NameChanged(object sender, TextChangedEventArgs args) =>
        IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(((TextBox)sender).Text);

    private void QueryChanged(object sender, TextChangedEventArgs args) => Filter();

    private void Filter()
    {
        var term = Search.Text.Trim();
        var visible = choices.Where(item => item.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            item.Id.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        filtering = true;
        try
        {
            StepList.ItemsSource = visible;
            foreach (var item in visible.Where(item => members.Contains(item.Id)))
                StepList.SelectedItems.Add(item);
        }
        finally
        {
            filtering = false;
        }
        Empty.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateCount();
    }

    private void MembersChanged(object sender, SelectionChangedEventArgs args)
    {
        if (filtering) return;
        foreach (var item in args.RemovedItems.OfType<WorkflowMemberChoice>()) members.Remove(item.Id);
        foreach (var item in args.AddedItems.OfType<WorkflowMemberChoice>()) members.Add(item.Id);
        UpdateCount();
    }

    private void UpdateCount() => CountLabel.Text = $"{members.Count} selected";
}

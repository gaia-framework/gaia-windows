using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightGoalForm : UserControl
{
    public InsightGoalEditor Editor { get; }

    public InsightGoalForm(InsightGoalEditor editor, string destination)
    {
        Editor = editor;
        InitializeComponent();
        DataContext = editor;
        Scope.Text = "Only in " + destination;
    }

    private void Add(object sender, RoutedEventArgs args)
    {
        if (DataContext is not InsightGoalEditor { CanAdd: true } editor)
            return;

        editor.AddStep();
        Steps.UpdateLayout();
        if (Steps.ContainerFromIndex(editor.Steps.Count - 1) is DependencyObject last &&
            Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(last) is UIElement field)
            field.Focus(FocusState.Programmatic);
    }

    private void Remove(object sender, RoutedEventArgs args)
    {
        if (DataContext is not InsightGoalEditor editor || sender is not Button { DataContext: InsightStepEditor step })
            return;

        if (editor.CanRemove)
            editor.Steps.Remove(step);
        else
        {
            step.Label = "";
            step.Estimate = "";
        }
    }

    private void ClearDate(object sender, RoutedEventArgs args)
    {
        if (DataContext is InsightGoalEditor editor)
            editor.TargetDate = null;
    }
}

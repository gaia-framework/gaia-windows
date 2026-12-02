using Gaia.Sdk.Contracts.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Prompts.Api;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.ObjectModel;
using System.Linq;

namespace GaiaDesktop.WinUI.Views.Dialogs
{
    public sealed partial class CreateEditPromptDialog : ContentDialog
    {
        public ObservableCollection<string> Variables { get; } = new();

        public PromptUpsertDraft? ResultDraft { get; private set; }

        private string? _editingVariable;

        public CreateEditPromptDialog()
        {
            this.InitializeComponent();
            UpdateVariablesUI();
        }

        public void LoadForCreate()
        {
            Title = "Create Prompt";
            PrimaryButtonText = "Create";

            NameTextBox.Text = "";
            DescriptionTextBox.Text = "";
            TemplateTextBox.Text = "";

            _editingVariable = null;
            EditVariablePanel.Visibility = Visibility.Collapsed;

            ValidationInfoBar.IsOpen = false;
            TemplateErrorInfoBar.IsOpen = false;

            UpdateVariablesUI();
        }

        public void LoadForEdit(string name, string? description, System.Collections.Generic.IReadOnlyList<PromptContentPiece> content)
        {
            Title = "Edit Prompt";
            PrimaryButtonText = "Save";

            NameTextBox.Text = name ?? "";
            DescriptionTextBox.Text = description ?? "";
            TemplateTextBox.Text = PromptTemplate.Reconstruct(content);

            _editingVariable = null;
            EditVariablePanel.Visibility = Visibility.Collapsed;

            ValidationInfoBar.IsOpen = false;
            TemplateErrorInfoBar.IsOpen = PromptTemplate.HasEmptyVariables(TemplateTextBox.Text);

            UpdateVariablesUI();
        }

        private void NameTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Clear global validation when user starts fixing
            ValidationInfoBar.IsOpen = false;
        }

        private void TemplateTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ValidationInfoBar.IsOpen = false;

            TemplateErrorInfoBar.IsOpen = PromptTemplate.HasEmptyVariables(TemplateTextBox.Text);
            UpdateVariablesUI();

            // If the variable being edited no longer exists, close editor
            if (!string.IsNullOrEmpty(_editingVariable) &&
                !Variables.Contains(_editingVariable))
            {
                _editingVariable = null;
                EditVariablePanel.Visibility = Visibility.Collapsed;
            }
        }

        private void UpdateVariablesUI()
        {
            var extracted = PromptTemplate.ExtractVariables(TemplateTextBox.Text ?? "");
            Variables.Clear();
            foreach (var v in extracted)
                Variables.Add(v);

            NoVariablesText.Visibility = Variables.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void VariableChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string varName && !string.IsNullOrWhiteSpace(varName))
            {
                _editingVariable = varName;
                EditVariableTextBox.Text = varName;
                EditVariablePanel.Visibility = Visibility.Visible;
                ValidationInfoBar.IsOpen = false;
            }
        }

        private void EditVariableTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ValidationInfoBar.IsOpen = false;
        }

        private void SaveVarButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_editingVariable))
                return;

            var newName = (EditVariableTextBox.Text ?? "").Trim();
            // Remove whitespace like your React UI
            newName = string.Concat(newName.Where(c => !char.IsWhiteSpace(c)));

            if (!PromptTemplate.IsValidVariableName(newName))
            {
                ValidationInfoBar.Title = "Invalid variable name";
                ValidationInfoBar.Message = "Use lowercase letters, numbers, and underscore only.";
                ValidationInfoBar.IsOpen = true;
                return;
            }

            TemplateTextBox.Text = PromptTemplate.RenameVariableInTemplate(
                TemplateTextBox.Text ?? "",
                _editingVariable,
                newName);

            _editingVariable = null;
            EditVariablePanel.Visibility = Visibility.Collapsed;
        }

        private void CancelVarButton_Click(object sender, RoutedEventArgs e)
        {
            _editingVariable = null;
            EditVariablePanel.Visibility = Visibility.Collapsed;
        }

        private void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            ValidationInfoBar.IsOpen = false;

            var name = (NameTextBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ValidationInfoBar.Title = "Name is required";
                ValidationInfoBar.Message = "Please enter a prompt name.";
                ValidationInfoBar.IsOpen = true;
                args.Cancel = true;
                return;
            }

            var template = TemplateTextBox.Text ?? "";
            if (PromptTemplate.HasEmptyVariables(template))
            {
                TemplateErrorInfoBar.IsOpen = true;
                ValidationInfoBar.Title = "Fix template variables";
                ValidationInfoBar.Message = "Variables must have a name. Please fix '{{}}' entries.";
                ValidationInfoBar.IsOpen = true;
                args.Cancel = true;
                return;
            }

            var content = PromptTemplate.Parse(template).ToList();
            if (PromptTemplate.IsEmptyContent(content))
            {
                ValidationInfoBar.Title = "Content is required";
                ValidationInfoBar.Message = "Please enter prompt content (text and/or variables).";
                ValidationInfoBar.IsOpen = true;
                args.Cancel = true;
                return;
            }

            var vars = PromptTemplate.ExtractVariables(template);

            ResultDraft = new PromptUpsertDraft
            {
                Name = name,
                Description = string.IsNullOrWhiteSpace(DescriptionTextBox.Text) ? null : DescriptionTextBox.Text.Trim(),
                Template = template,
                Content = content,
                Variables = vars
            };
        }
    }
}

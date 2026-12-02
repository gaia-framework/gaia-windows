using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.WinUI.Common.Selectors
{
    public class ChatMessageTemplateSelector : DataTemplateSelector
    {
        // These templates are assigned by the XAML object writer before selection occurs.
        // XAML object construction assigns this template before the selector is invoked.
        public DataTemplate UserMessageTemplate { get; set; } = null!;

        // XAML object construction assigns this template before the selector is invoked.
        public DataTemplate BotMessageTemplate { get; set; } = null!;

        // XAML object construction assigns this template before the selector is invoked.
        public DataTemplate ErrorMessageTemplate { get; set; } = null!;

        // XAML object construction assigns this template before the selector is invoked.
        public DataTemplate ToolApprovalMessageTemplate { get; set; } = null!;

        public DataTemplate? SubagentActivityTemplate { get; set; }

        public DataTemplate? VoiceTaskResultTemplate { get; set; }

        protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
        {
            if (item is not ChatMessageViewModel message)
            {
                return base.SelectTemplateCore(item, container);
            }

            if (message is GaiaDesktop.Shared.ViewModels.Subagents.SubagentActivityMessageViewModel && SubagentActivityTemplate != null) return SubagentActivityTemplate;

            if (message is ToolApprovalMessageViewModel)
            {
                return ToolApprovalMessageTemplate;
            }

            if (message.IsErrorMessage)
            {
                return ErrorMessageTemplate;
            }

            if (message.IsVoiceTaskResult && VoiceTaskResultTemplate != null)
                return VoiceTaskResultTemplate;

            if (message.IsUser)
            {
                return UserMessageTemplate;
            }
            else
            {
                return BotMessageTemplate;
            }
        }
    }
}

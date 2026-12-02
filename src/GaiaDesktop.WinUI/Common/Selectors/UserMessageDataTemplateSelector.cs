using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.WinUI.Common.Selectors
{
    public class UserMessageDataTemplateSelector : DataTemplateSelector
    {
        // These templates are assigned by the XAML object writer before selection occurs.
        // XAML object construction assigns these templates before the selector is invoked.
        public DataTemplate UserMessageWithImageTemplate { get; set; } = null!;
        // XAML object construction assigns these templates before the selector is invoked.
        public DataTemplate UserMessageWithoutImageTemplate { get; set; } = null!;

        protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
        {
            if (item is ChatMessageViewModel chatMessage)
            {
                if (chatMessage.HasMedia)
                {
                    return UserMessageWithImageTemplate;
                }
                else
                {
                    return UserMessageWithoutImageTemplate;
                }
            }

            return base.SelectTemplateCore(item, container);
        }
    }
}

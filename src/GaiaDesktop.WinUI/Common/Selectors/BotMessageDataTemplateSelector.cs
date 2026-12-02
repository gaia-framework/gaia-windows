using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.WinUI.Common.Selectors
{
    public class BotMessageDataTemplateSelector : DataTemplateSelector
    {
        // These templates are assigned by the XAML object writer before selection occurs.
        // XAML object construction assigns these templates before the selector is invoked.
        public DataTemplate BotMessageWithImageTemplate { get; set; } = null!;
        // XAML object construction assigns these templates before the selector is invoked.
        public DataTemplate BotMessageWithoutImageTemplate { get; set; } = null!;

        protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
        {
            if (item is ChatMessageViewModel)
            {
                // The media-aware template also handles ordinary text. A selector is not
                // re-run when a streamed message gains its first image; keep one mounted
                // template from the start so delayed native output cannot disappear.
                return BotMessageWithImageTemplate;
            }

            return base.SelectTemplateCore(item, container);
        }
    }
}

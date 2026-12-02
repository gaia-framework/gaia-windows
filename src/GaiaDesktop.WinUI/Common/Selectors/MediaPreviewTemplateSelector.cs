using Gaia.Sdk.Contracts.Dto.Media;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Common.Selectors
{
    public sealed class MediaPreviewTemplateSelector : DataTemplateSelector
    {
        // These templates are assigned by the XAML object writer before selection occurs.
        public DataTemplate ImageTemplate { get; set; } = null!;
        // These templates are assigned by the XAML object writer before selection occurs.
        public DataTemplate AudioTemplate { get; set; } = null!;
        // These templates are assigned by the XAML object writer before selection occurs.
        public DataTemplate VideoTemplate { get; set; } = null!;
        // These templates are assigned by the XAML object writer before selection occurs.
        public DataTemplate FileTemplate { get; set; } = null!;

        protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
        {
            return item switch
            {
                MediaDto { IsImage: true } => ImageTemplate,
                MediaDto { IsAudio: true } => AudioTemplate,
                MediaDto { IsVideo: true } => VideoTemplate,
                _ => FileTemplate,
            };
        }
    }
}

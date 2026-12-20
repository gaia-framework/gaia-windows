using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Windows.Storage;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;

namespace GaiaDesktop.WinUI.Common.Converters
{
    public class FilePathToImageSourceConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var imagePath = value as string;
            if (string.IsNullOrWhiteSpace(imagePath))
                return DependencyProperty.UnsetValue;

            var bitmapImage = new BitmapImage();

            // XAML binds to this bitmap immediately while its source loads.
            _ = LoadImageAsync(bitmapImage, imagePath);

            return bitmapImage;
        }

        private static async Task LoadImageAsync(BitmapImage bitmapImage, string imagePath)
        {
            try
            {
                // Obtain the StorageFile from the path and set it as the image source
                var storageFile = await StorageFile.GetFileFromPathAsync(imagePath);
                using (var stream = await storageFile.OpenReadAsync())
                {
                    await bitmapImage.SetSourceAsync(stream);
                }
            }
            catch (Exception ex)
            {
                // Handle exceptions (e.g., file not found, access denied).
                // Depending on your needs, you might want to log the error
                // or set a default image in case of failure.
                Debug.WriteLine($"Error loading image: {ex.Message}");
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotImplementedException();
        }
    }
}

namespace GaiaDesktop.Shared.Models.Image
{
    /// <summary>
    /// Represents an image saved to the application folder
    /// </summary>
    public class ImageResult
    {
        public string Url { get; set; } = string.Empty;
        public byte[] Bytes { get; set; } = [];
        public string RelativePath { get; set; } = string.Empty;
    }
}

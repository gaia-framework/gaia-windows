using System.IO;

namespace Gaia.Sdk.Contracts.Models.Speech
{
    public sealed class SpeechAudioResult : IAsyncDisposable
    {
        public SpeechAudioResult(Stream content, string? contentType)
        {
            ArgumentNullException.ThrowIfNull(content);
            Content = content;
            ContentType = contentType;
        }

        public Stream Content { get; }

        public string? ContentType { get; }

        public ValueTask DisposeAsync() => Content.DisposeAsync();
    }
}

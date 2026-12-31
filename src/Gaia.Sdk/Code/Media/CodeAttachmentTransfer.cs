using System.Globalization;
using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed partial class CodeSessionsClient
{
    private const int ChunkLength = 196_608;

    private sealed record ChunkReceipt(int Offset, CodeAttachment? Attachment);

    private sealed record AttachmentChunk(int Offset, bool Done, byte[] Data);

    internal static void ApplyAttachments(Dictionary<string, object?> body, IReadOnlyList<Guid> attachmentIds)
    {
        ArgumentNullException.ThrowIfNull(attachmentIds);
        if (attachmentIds.Count == 0) return;

        var ids = attachmentIds.ToArray();
        if (ids.Length > CodeAttachment.CountLimit || !ids.All(CodeAttachment.ValidId) ||
            ids.Distinct().Count() != ids.Length)
            throw new ArgumentException("Expected distinct attachment IDs.", nameof(attachmentIds));

        body["attachmentIds"] = ids;
    }

    /// <summary>Upload one item. On interruption, reopen the same content at byte zero and reuse its ID.</summary>
    public async Task UploadAttachmentAsync(CodeAttachment attachment, Stream input, IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        ArgumentNullException.ThrowIfNull(input);
        if (!attachment.Valid || !input.CanRead || input.CanSeek && input.Length - input.Position != attachment.Size)
            throw new ArgumentException("Check the attachment name, size and format.", nameof(attachment));

        var scope = CurrentScope;
        byte[] buffer = new byte[Math.Min(attachment.Size, ChunkLength)];
        int offset = 0;
        while (offset < attachment.Size)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(attachment.Size - offset, ChunkLength);
            await input.ReadExactlyAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            var upload = new
            {
                attachment.Id,
                attachment.Name,
                attachment.MimeType,
                attachment.Size,
                offset,
                data = buffer.AsMemory(0, count)
            };
            var receipt = await SendScopedAsync<ChunkReceipt>(HttpMethod.Post, "/code/attachments", upload,
                cancellationToken, scope).ConfigureAwait(false);

            offset += count;
            if (receipt.Offset != offset || receipt.Attachment != (offset == attachment.Size ? attachment : null))
                throw new JsonException("The uploaded attachment was not acknowledged.");

            progress?.Report(offset);
        }
    }

    /// <summary>Stream one attachment into a caller-owned destination. Discard partial output on failure.</summary>
    public async Task DownloadAttachmentAsync(string sessionId, CodeAttachment attachment, Stream destination,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        ArgumentNullException.ThrowIfNull(destination);
        if (!attachment.Valid || !destination.CanWrite)
            throw new ArgumentException("Invalid attachment or output stream.");

        var scope = CurrentScope;
        var route = $"{Path(sessionId)}/attachments/{attachment.Id:D}";
        int offset = 0;
        while (offset < attachment.Size)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await SendScopedAsync<AttachmentChunk>(HttpMethod.Get,
                string.Create(CultureInfo.InvariantCulture, $"{route}?offset={offset}"), null, cancellationToken, scope)
                .ConfigureAwait(false);
            if (page.Data is not { Length: > 0 and <= ChunkLength } || page.Offset != offset + page.Data.Length ||
                page.Offset > attachment.Size || page.Done != (page.Offset == attachment.Size))
                throw new JsonException("Unexpected attachment offset or length.");

            await destination.WriteAsync(page.Data, cancellationToken).ConfigureAwait(false);
            offset = page.Offset;
        }
    }
}

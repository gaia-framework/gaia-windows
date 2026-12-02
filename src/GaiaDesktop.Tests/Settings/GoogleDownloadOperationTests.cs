using Gaia.Sdk.Contracts.Models.Integrations;
using GaiaDesktop.WinUI.Controls;

namespace GaiaDesktop.Tests;

public sealed class GoogleDownloadOperationTests
{
    private static readonly string DownloadId = new('a', 32);
    private static readonly string DownloadPath = "/integrations/google/downloads/" + DownloadId;

    [Fact]
    public async Task StreamedTextUpdates_PreservePendingTransferAndSaveForTheSameDownload()
    {
        using var download = new GoogleDownloadOperation(DownloadId);
        var transfer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingTransfer = transfer.Task.WaitAsync(download.Token);

        download.CancelIfMissing(GoogleDownloadLink.ParseText($"[report]({DownloadPath}) More streamed text."));

        Assert.False(download.Token.IsCancellationRequested);
        Assert.False(pendingTransfer.IsCompleted);

        transfer.SetResult(true);

        Assert.True(await pendingTransfer);

        var save = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingSave = save.Task.WaitAsync(download.Token);

        download.CancelIfMissing(GoogleDownloadLink.ParseText($"Updated [report label]({DownloadPath}) and [another file](/integrations/google/downloads/{new string('b', 32)})."));

        Assert.False(download.Token.IsCancellationRequested);
        Assert.False(pendingSave.IsCompleted);

        save.SetResult(true);

        Assert.True(await pendingSave);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[other](/integrations/google/downloads/bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb)")]
    [InlineData("[external](https://example.test/integrations/google/downloads/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa)")]
    public async Task RemovingTheActiveLink_CancelsPendingWorkAndDoesNotResumeWhenReadded(string updatedText)
    {
        using var download = new GoogleDownloadOperation(DownloadId);
        var work = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingWork = work.Task.WaitAsync(download.Token);

        download.CancelIfMissing(GoogleDownloadLink.ParseText(updatedText));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pendingWork);

        download.CancelIfMissing(GoogleDownloadLink.ParseText($"[report]({DownloadPath})"));

        Assert.True(download.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task Cancel_StillCancelsPendingWorkWhileTheLinkRemainsPresent()
    {
        using var download = new GoogleDownloadOperation(DownloadId);
        var work = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingWork = work.Task.WaitAsync(download.Token);

        download.CancelIfMissing(GoogleDownloadLink.ParseText($"[report]({DownloadPath})"));
        download.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pendingWork);
    }

    [Theory]
    [InlineData("google", "microsoft")]
    [InlineData("microsoft", "google")]
    public void ReceiptFormattingChanges_PreserveThePendingDownloadButDoNotChangeItsProvider(string provider, string otherProvider)
    {
        var path = $"/integrations/{provider}/downloads/{DownloadId}";
        using var download = new GoogleDownloadOperation(DownloadId, provider);

        download.CancelIfMissing(GoogleDownloadLink.ParseText($"**Download:** `{path}`"));
        download.CancelIfMissing(GoogleDownloadLink.ParseText($"[fixture]({path})"));
        download.CancelIfMissing(GoogleDownloadLink.ParseText(path));

        Assert.False(download.Token.IsCancellationRequested);

        download.CancelIfMissing(GoogleDownloadLink.ParseText($"/integrations/{otherProvider}/downloads/{DownloadId}"));

        Assert.True(download.Token.IsCancellationRequested);
    }
}

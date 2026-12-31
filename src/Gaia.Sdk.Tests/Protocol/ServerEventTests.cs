using System.Text;
using Gaia.Sdk.Protocol;

namespace Gaia.Sdk.Tests;

public sealed class ServerEventTests
{
    [Fact]
    public async Task SplitCrLfPreservesMultilineDataAndIgnoresEmptyAndUnterminatedBlocks()
    {
        const string events = "id: 17\r\nevent: part\r\ndata: first\r\ndata: second\r\n\r\n"
            + ": empty\r\rdata: next\n\ndata: incomplete\n";
        using var content = new StreamContent(new ByteStream(Encoding.UTF8.GetBytes(events)));
        var received = await ReadAllAsync(content, CancellationToken.None);

        Assert.Equal([new ServerEvent("part", 17, "first\nsecond"), new ServerEvent(null, null, "next")], received);
    }

    [Fact]
    public async Task EventLimitIncludesCommentsAndUnfinishedLinesAndResetsAfterBlankLine()
    {
        const int limit = 1_048_576;
        const string body = "\ndata: ok\n";
        string comment = new('x', limit - body.Length - 1);
        using var exact = new StringContent(":" + comment + body + "\ndata: after\n\n");
        var events = await ReadAllAsync(exact, CancellationToken.None);
        Assert.Equal(["ok", "after"], events.Select(item => item.Data));

        using var overflow = new StringContent(":" + new string('x', limit));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAllAsync(overflow, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationBetweenEventsStopsDeliveryEvenWithBufferedData(bool splitReads)
    {
        using var cancellation = new CancellationTokenSource();
        const string body = "data: first\n\ndata: ignored\n\n";
        using HttpContent content = splitReads
            ? new StreamContent(new ByteStream(Encoding.UTF8.GetBytes(body)))
            : new StringContent(body);
        await using var events = ServerEvent.ReadAsync(content, cancellation.Token).GetAsyncEnumerator();

        Assert.True(await events.MoveNextAsync());
        Assert.Equal("first", events.Current.Data);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => events.MoveNextAsync().AsTask());
    }

    private static async Task<List<ServerEvent>> ReadAllAsync(HttpContent content, CancellationToken token)
    {
        var events = new List<ServerEvent>();
        await foreach (var item in ServerEvent.ReadAsync(content, token))
            events.Add(item);

        return events;
    }

    private sealed class ByteStream(byte[] content) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], cancellationToken);
    }
}

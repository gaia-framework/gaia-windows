using System.Globalization;
using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed record CodeHistoryPage(int HistoryStart, int HistoryTotal, CodeTurn[] History);

public sealed partial class CodeSessionsClient
{
    /// <summary>Read one ascending page. Before is exclusive and start is inclusive.</summary>
    public async Task<CodeHistoryPage> GetHistoryPageAsync(string id, int? before = null,
        int? start = null, CancellationToken cancellationToken = default)
    {
        if (before.HasValue == start.HasValue || before is <= 0 || start is < 0)
            throw new ArgumentException("Specify a positive before position or a nonnegative start.");

        var query = before.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"before={before.Value}")
            : string.Create(CultureInfo.InvariantCulture, $"start={start}");
        var result = await SendScopedAsync<CodeHistoryPage>(HttpMethod.Get,
            $"{Path(id)}/history?{query}", null, cancellationToken);

        if (result.HistoryStart < 0 || result.HistoryTotal < result.HistoryStart ||
            result.History == null || result.History.Length > result.HistoryTotal - result.HistoryStart ||
            result.History.Any(turn => turn == null) ||
            result.History.Length == 0 && (before.HasValue || result.HistoryStart < result.HistoryTotal) ||
            before.HasValue && result.HistoryStart + result.History.Length != before ||
            start.HasValue && result.HistoryStart != start)
            throw new JsonException("The conversation page does not match the requested position.");

        return result;
    }
}

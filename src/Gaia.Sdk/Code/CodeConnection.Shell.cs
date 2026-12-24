using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed record CodeShell(string Id, string Revision, long Sequence, string Output);

public sealed partial class CodeConnection
{
    private sealed record CloseResult(bool Closed);

    public Task<CodeShell> OpenShellAsync(string sessionId, long version, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        return ShellAsync(sessionId, new { op = "open", version }, null, token);
    }

    public Task<CodeShell> ReadShellAsync(string sessionId, CodeShell shell, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(shell);
        return ShellAsync(sessionId, new { op = "read", shell.Id }, shell, token);
    }

    public Task<CodeShell> SendLineAsync(string sessionId, CodeShell shell, string line, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(line);
        if (line.Any(char.IsControl))
            throw new ArgumentException("Send one line without control characters.", nameof(line));

        return ShellAsync(sessionId, new { op = "line", shell.Id, shell.Sequence, line }, shell, token);
    }

    public Task<CodeShell> InterruptShellAsync(string sessionId, CodeShell shell, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(shell);
        return ShellAsync(sessionId, new { op = "interrupt", shell.Id, shell.Sequence }, shell, token);
    }

    public async Task CloseShellAsync(string sessionId, CodeShell shell, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(shell);
        var result = await Sessions.ReadWorkspaceAsync<CloseResult>(HttpMethod.Post, CodeSessionsClient.Path(sessionId) + "/shell",
            new { op = "close", shell.Id }, token);
        if (!result.Closed)
            throw new JsonException("Shell closure was not confirmed.");
    }

    private async Task<CodeShell> ShellAsync(string id, object payload, CodeShell? previous, CancellationToken token)
    {
        var result = await Sessions.ReadWorkspaceAsync<CodeShell>(HttpMethod.Post, CodeSessionsClient.Path(id) + "/shell",
            payload, token);
        if (result.Sequence < 0 || result.Output == null || string.IsNullOrWhiteSpace(result.Id) ||
            string.IsNullOrWhiteSpace(result.Revision) || (previous != null && (result.Id != previous.Id ||
            result.Revision != previous.Revision || result.Sequence < previous.Sequence)))
            throw new JsonException("Invalid shell snapshot.");

        return result;
    }
}

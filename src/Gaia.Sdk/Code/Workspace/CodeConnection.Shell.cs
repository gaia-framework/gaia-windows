using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Code;

public sealed record CodeShell(string Id, string Revision, long Sequence, string Output)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? IdleTimeoutSeconds { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Dap { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DebugOnly { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeDebugSnapshot? Debug { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeDebugAdapter[]? Adapters { get; init; }

    /// <summary>An explicit empty list disables debugging even when a legacy flag is set.</summary>
    [JsonIgnore]
    public CodeDebugAdapter[] AvailableAdapters => Dap ? Adapters ?? CodeDebugAdapter.Legacy : [];
}

public sealed partial class CodeConnection
{
    private sealed record CloseResult(bool Closed);

    public Task<CodeShell> OpenShellAsync(string sessionId, long version, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        return ShellAsync(sessionId, new { op = "open", version }, null, token);
    }

    /// <summary>
    /// Request a debugger-only copy. Existing terminals and older servers can return a full
    /// shell instead. Inspect <see cref="CodeShell.DebugOnly"/> before offering commands.
    /// </summary>
    public Task<CodeShell> OpenDebugShellAsync(string sessionId, long version, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        return ShellAsync(sessionId, new { op = "open", version, debugOnly = true }, null, token);
    }

    public Task<CodeShell> ReadShellAsync(string sessionId, CodeShell shell, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(shell);
        return ShellAsync(sessionId, new { op = "read", shell.Id }, shell, token);
    }

    public Task<CodeShell> SendLineAsync(string sessionId, CodeShell shell, string line, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(shell);
        RequireCommandAccess(shell);
        ArgumentNullException.ThrowIfNull(line);
        if (line.Any(char.IsControl))
            throw new ArgumentException("Send one line without control characters.", nameof(line));

        return ShellAsync(sessionId, new { op = "line", shell.Id, shell.Sequence, line }, shell, token);
    }

    public Task<CodeShell> InterruptShellAsync(string sessionId, CodeShell shell, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(shell);
        RequireCommandAccess(shell);
        return ShellAsync(sessionId, new { op = "interrupt", shell.Id, shell.Sequence }, shell, token);
    }

    private static void RequireCommandAccess(CodeShell shell)
    {
        if (shell.DebugOnly)
            throw new InvalidOperationException("This workspace only allows debugger commands.");
    }

    public async Task<CodeShell> DebugAsync(string sessionId, CodeShell shell, CodeDebugRequest command,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(command);

        var result = await ShellAsync(sessionId, command.ForShell(shell), shell, token);
        if (result.Sequence <= shell.Sequence)
            throw new JsonException("The debugger did not acknowledge this command.");

        return result;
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
        if (result.Adapters?.Any(item => item is not { Valid: true }) == true ||
            result.Debug is { Valid: false } || result.Sequence < 0 || result.Output == null || string.IsNullOrWhiteSpace(result.Id) ||
            string.IsNullOrWhiteSpace(result.Revision) || (previous != null && (result.Id != previous.Id ||
            result.DebugOnly != previous.DebugOnly || result.Revision != previous.Revision || result.Sequence < previous.Sequence)))
            throw new JsonException("Invalid shell snapshot.");

        return result;
    }
}

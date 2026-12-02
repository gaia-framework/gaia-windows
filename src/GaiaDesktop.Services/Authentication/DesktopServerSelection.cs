using Gaia.Sdk.Auth;
using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace GaiaDesktop.Services.Authentication;

public sealed class DesktopServerSelection
{
    private readonly string _path;
    private readonly Func<ServerProfile, CancellationToken, Task> _confirm;
    private readonly Func<string, CancellationToken, Task<ServerProfile>> _discover;
    private readonly object _writeGate = new();
    private volatile SelectedServer? _current;

    public SelectedServer? Current => _current;

    public DesktopServerSelection(IConfiguration configuration)
        : this(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GaiaFramework", "Desktop",
                string.Equals(configuration["Desktop:LaunchProtocol"], "gaiadesktop", StringComparison.OrdinalIgnoreCase) ? "Release" : "SelfHosted",
                "server.json"), ServerDiscovery.ConfirmAsync)
    {
    }

    internal DesktopServerSelection(string path, Func<ServerProfile, CancellationToken, Task> confirm,
        Func<string, CancellationToken, Task<ServerProfile>>? discover = null)
    {
        _path = path;
        _confirm = confirm;
        _discover = discover ?? ReviewAsync;
        _current = ReadSelection(_path);
    }

    internal static SelectedServer? ReadSelection(string path)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<SelectedServer>(File.ReadAllText(path));
            return saved is not null && saved.Generation != Guid.Empty && ServerDiscovery.IsValidProfile(saved.Profile)
                ? saved : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static Task<ServerProfile> ReviewAsync(string address, CancellationToken token) =>
        ServerDiscovery.DiscoverAsync(address, token);

    public async Task SaveAsync(ServerProfile reviewed, CancellationToken token)
    {
        await _confirm(reviewed, token);
        lock (_writeGate)
        {
            WriteSelection(new SelectedServer(reviewed, Guid.NewGuid()), token);
        }
    }

    internal async Task<SelectedServer> RevalidateAsync(CancellationToken token)
    {
        var saved = Current ?? throw new InvalidOperationException("Choose a GAIA server first.");
        var discovered = await _discover(saved.Profile.Website, token);
        if (discovered.Website != saved.Profile.Website || discovered.Issuer != saved.Profile.Issuer)
            throw new InvalidDataException("The GAIA website or account server changed. Use Change server to review it.");

        await _confirm(discovered, token);
        lock (_writeGate)
        {
            token.ThrowIfCancellationRequested();
            var current = Current;
            if (current is null || current.Generation != saved.Generation || ReadSelection(_path) != current)
                throw new InvalidDataException("The selected GAIA server changed. Reopen the app to use the new selection.");
            if (current.Profile == discovered)
                return current;
            if (current != saved)
                throw new InvalidDataException("The GAIA server settings changed during discovery. Try again.");

            var updated = saved with { Profile = discovered };
            WriteSelection(updated, token);
            _current = updated;
            return updated;
        }
    }

    private void WriteSelection(SelectedServer next, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(_path)!;
        var temporary = Path.Combine(directory, Guid.NewGuid() + ".tmp");
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temporary, JsonSerializer.Serialize(next));
            token.ThrowIfCancellationRequested();
            File.Move(temporary, _path, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ServerSelectionStorageException(error);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public sealed record SelectedServer(ServerProfile Profile, Guid Generation);
}

public sealed class ServerSelectionStorageException(Exception cause) : IOException(
    "GAIA verified the server but couldn't save it on this device. Check available disk space and write access, then select Connect to retry.",
    cause);

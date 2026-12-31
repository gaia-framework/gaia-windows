using System.Globalization;
using System.Text.Json;

namespace Gaia.Sdk.Code;

/// <summary>GitHub identity from the signed-in user's connection. No token or remote URL is accepted.</summary>
public record CodeGitHubRepository(string Repository, string RepositoryId, string Branch, bool Private);

public sealed record CodeManagedRepository(string Repository, string RepositoryId, string Branch, bool Private,
    string TargetId, string Revision, DateTimeOffset UpdatedAt)
    : CodeGitHubRepository(Repository, RepositoryId, Branch, Private);

public sealed record CodeRepositoryCatalog(bool Connected, CodeManagedRepository[] Imported,
    CodeGitHubRepository[] Available, int Page, bool HasMore, int Limit);

public sealed partial class CodeSessionsClient
{
    private const string CatalogRoute = "/code/github/repositories";

    private sealed record ManagedReceipt(bool Ok);

    public async Task<CodeRepositoryCatalog> GitHubRepositoriesAsync(CodeCapabilities access, string? search = null,
        int page = 1, CancellationToken token = default)
    {
        RequireCatalog(access);
        if (page is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(page));
        var query = search?.Trim();
        if (query?.Length > 100 || query?.Any(char.IsControl) == true)
            throw new ArgumentException("Use up to 100 characters.", nameof(search));
        var route = CatalogRoute + "?page=" + page.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(query)) route += "&q=" + Uri.EscapeDataString(query);
        var catalog = await SendScopedAsync<CodeRepositoryCatalog>(HttpMethod.Get, route, null, token);
        if (catalog.Page != page || catalog.Limit is < 0 or > 128 ||
            catalog.Imported is not { Length: <= 128 } || catalog.Available is not { Length: <= 25 } ||
            !catalog.Imported.All(ValidImport) || !catalog.Available.All(ValidGitHubIdentity))
            throw new JsonException("Unexpected GitHub repository listing.");
        return catalog;
    }

    public Task ImportRepositoryAsync(CodeCapabilities access, CodeGitHubRepository source, CancellationToken token = default)
    {
        RequireCatalog(access);
        if (!ValidGitHubIdentity(source)) throw new ArgumentException("Invalid GitHub repository.", nameof(source));
        return ChangeRepositoryAsync(new { action = "import", source.Repository, source.RepositoryId }, token);
    }

    public Task RefreshRepositoryAsync(CodeCapabilities access, CodeManagedRepository source, CancellationToken token = default)
        => UpdateRepositoryAsync(access, source, "refresh", token);

    public Task RemoveRepositoryAsync(CodeCapabilities access, CodeManagedRepository source, CancellationToken token = default)
        => UpdateRepositoryAsync(access, source, "remove", token);

    private Task UpdateRepositoryAsync(CodeCapabilities access, CodeManagedRepository source, string action, CancellationToken token)
    {
        RequireCatalog(access);
        if (!ValidImport(source)) throw new ArgumentException("Expected a reviewed import revision.", nameof(source));
        return ChangeRepositoryAsync(new { action, source.TargetId, source.Revision }, token);
    }

    private async Task ChangeRepositoryAsync(object body, CancellationToken token)
    {
        var receipt = await SendScopedAsync<ManagedReceipt>(HttpMethod.Post, CatalogRoute, body, token);
        if (!receipt.Ok) throw new JsonException("Repository update was not confirmed.");
    }

    private static bool ValidImport(CodeManagedRepository? item) => item != null &&
        ValidGitHubIdentity(item) && ValidId(item.TargetId) && CodeConnection.ValidBase(item.Revision);

    private static bool ValidGitHubIdentity(CodeGitHubRepository? item) =>
        item?.Repository?.Split('/') is [var owner, var name] && ValidPart(owner) && ValidPart(name) &&
        item.RepositoryId is { Length: > 0 and <= 24 } && item.RepositoryId.All(char.IsAsciiDigit) &&
        !string.IsNullOrWhiteSpace(item.Branch) && !item.Branch.Any(char.IsControl);

    private static bool ValidPart(string part) => part.Length > 0 && part is not ("." or "..") &&
        part.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_');

    private static void RequireCatalog(CodeCapabilities access)
    {
        ArgumentNullException.ThrowIfNull(access);
        if (!access.CanManageRepositories) throw new InvalidOperationException("Repository management is unavailable.");
    }
}

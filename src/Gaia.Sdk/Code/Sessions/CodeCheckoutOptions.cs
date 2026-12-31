namespace Gaia.Sdk.Code;

/// <summary>Creation-only restrictions. An empty additional target list restricts work to
/// the primary repository. A null list uses the server's approved group.</summary>
public sealed record CodeCheckoutOptions(string? AccessMode = null, string? BaseBranch = null,
    IReadOnlyList<string>? AdditionalTargetIds = null)
{
    internal void Apply(Dictionary<string, object?> body, string primary, bool voice = false)
    {
        if (AccessMode is not (null or "read" or "workspace" or "full") || (voice && AccessMode == "full"))
            throw new ArgumentException("Select an available session access mode.");
        if (AccessMode is "read" or "full") body["accessMode"] = AccessMode;

        if (BaseBranch != null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(BaseBranch);
            body["baseBranch"] = BaseBranch;
        }

        if (AdditionalTargetIds is not { } selection) return;
        var ids = selection.ToArray();
        if (ids.Any(string.IsNullOrWhiteSpace) || ids.Contains(primary, StringComparer.Ordinal) ||
            ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
            throw new ArgumentException("Select distinct additional repositories.");

        body["additionalTargetIds"] = ids;
    }
}

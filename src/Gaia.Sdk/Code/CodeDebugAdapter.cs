namespace Gaia.Sdk.Code;

/// <summary>Launch options advertised by the current shell owner.</summary>
public sealed record CodeDebugAdapter(string Id, string Label, string[] Extensions, string[] Features, string[] Modes)
{
    public static CodeDebugAdapter[] Legacy =>
    [
        new("node", "Node.js", [".js", ".cjs", ".mjs"], [], ["run"]),
        new("python", "Python", [".py"], [], ["run"])
    ];

    internal bool Valid => !string.IsNullOrWhiteSpace(Id) && !string.IsNullOrWhiteSpace(Label) &&
        Extensions != null && Extensions.All(ext => ext is { Length: > 1 } && ext.StartsWith('.')) &&
        Features != null && Modes is { Length: > 0 };

    public bool Offers(string feature) => Features.Contains(feature, StringComparer.Ordinal);

    public bool Supports(string path) => CodeDebugRequest.ValidPath(path) &&
        Extensions.Any(ext => path.EndsWith(ext, StringComparison.Ordinal));
}

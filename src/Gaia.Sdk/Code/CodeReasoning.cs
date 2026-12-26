namespace Gaia.Sdk.Code;

/// <summary>
/// Default preserves the current effort. Automatic explicitly clears a prior override.
/// A named effort must come from this server's capabilities for the chosen model.
/// </summary>
public readonly record struct CodeReasoning
{
    public bool Specified { get; }
    public string? Level { get; }

    private readonly string? selectedModel;

    private CodeReasoning(string? level, string? model = null)
    {
        Specified = true;
        Level = level;
        selectedModel = model;
    }

    public static CodeReasoning Automatic => new(null);

    internal static bool IsLevel(string? value) => value is { Length: > 0 and <= 32 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static CodeReasoning Select(CodeCapabilities access, string model, string level)
    {
        ArgumentNullException.ThrowIfNull(access);
        if (!access.EffortsFor(model).Contains(level, StringComparer.Ordinal))
            throw new ArgumentException("Reasoning level unavailable for this model.", nameof(level));

        return new(level, model);
    }

    internal void Apply(Dictionary<string, object?> body, string? model)
    {
        if (selectedModel != null && model != null && selectedModel != model)
            throw new ArgumentException("Select a reasoning level for the new model.", nameof(model));
        if (Specified) body["reasoningEffort"] = Level;
    }
}

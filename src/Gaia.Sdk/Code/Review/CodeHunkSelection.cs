namespace Gaia.Sdk.Code;

/// <summary>A selected range bound to the exact comparison shown during review.</summary>
public sealed record CodeHunkSelection(CodeReview Comparison, string Scope, string Path, string Range);

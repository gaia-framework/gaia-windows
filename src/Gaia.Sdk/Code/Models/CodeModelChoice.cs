namespace Gaia.Sdk.Code;

/// <summary>Preserves a user's pending choice only within the same session and model.</summary>
public sealed class CodeModelChoice
{
    private string? sessionId;
    private string? activeModel;
    private bool visible;

    public string? Resolve(CodeCapabilities? access, CodeSession? session, string? pending)
    {
        bool preserve = visible && sessionId == session?.Id && activeModel == session?.Model;
        sessionId = session?.Id;
        activeModel = session?.Model;
        if (access == null || !access.CanChooseModel(session))
        {
            visible = false;
            return null;
        }

        visible = true;
        var preferred = preserve && pending != null ? pending : activeModel;
        return preferred == null || access.GetModelChoices().Contains(preferred, StringComparer.Ordinal)
            ? access.SelectModel(preferred) : null;
    }
}

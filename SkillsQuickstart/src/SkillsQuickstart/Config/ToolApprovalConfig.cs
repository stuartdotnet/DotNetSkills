namespace SkillsQuickstart.Config;

/// <summary>
/// Controls whether tool calls need a human to approve them before they run.
/// Bound from appsettings.json "ToolApproval" section.
/// </summary>
public class ToolApprovalConfig
{
    public const string SectionName = "ToolApproval";

    /// <summary>
    /// When false, every tool call runs without asking. Default: true.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Tools that run without asking. Exact names, or a prefix ending in '*' (e.g. "get_*").
    /// Everything else prompts.
    /// </summary>
    public List<string> AutoApprove { get; set; } = new();
}

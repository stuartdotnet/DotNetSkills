namespace SkillsQuickstart.Services;

/// <summary>
/// The outcome of a single tool call.
/// </summary>
/// <remarks>
/// Tool failures are returned to the model as text so it can recover, which means they
/// never surface as exceptions. <see cref="IsError"/> keeps the failure visible to the caller.
/// </remarks>
public record ToolExecutionResult(string Content, bool IsError)
{
    public static ToolExecutionResult Ok(string content) => new(content, false);
    public static ToolExecutionResult Error(string content) => new(content, true);
}

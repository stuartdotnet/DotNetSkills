using SkillsCore.Models;

namespace SkillsQuickstart.Services;

/// <summary>
/// Result of a skill execution.
/// </summary>
public class SkillExecutionResult
{
    /// <summary>
    /// The final text response from the LLM.
    /// </summary>
    public string Response { get; init; } = string.Empty;

    /// <summary>
    /// Number of LLM turns taken.
    /// </summary>
    public int TurnCount { get; init; }

    /// <summary>
    /// Tool calls that were executed during this session.
    /// </summary>
    public IReadOnlyList<ToolCallRecord> ToolCalls { get; init; } = Array.Empty<ToolCallRecord>();

    /// <summary>
    /// Whether the execution completed successfully.
    /// </summary>
    public bool Success { get; init; }

    /// <summary>
    /// Error message if execution failed.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// The finish reason of the last model call (Stop, Length, ContentFilter...).
    /// </summary>
    public string? FinishReason { get; init; }

    /// <summary>
    /// Total input tokens across every turn. Each turn resends the full history.
    /// </summary>
    public int InputTokens { get; init; }

    /// <summary>
    /// Total output tokens across every turn.
    /// </summary>
    public int OutputTokens { get; init; }

    /// <summary>
    /// Tool calls that did not succeed (failed, denied, or not permitted).
    /// </summary>
    public int ToolErrorCount => ToolCalls.Count(t => t.Outcome != ToolCallOutcome.Succeeded);

    /// <summary>
    /// True when the model finished normally but at least one tool call didn't succeed.
    /// The model saw the error and carried on, so the answer may be built on missing data.
    /// </summary>
    public bool CompletedWithToolErrors => Success && ToolErrorCount > 0;
}

/// <summary>
/// What happened to a requested tool call.
/// </summary>
public enum ToolCallOutcome
{
    /// <summary>The tool ran and reported success.</summary>
    Succeeded,
    /// <summary>The tool ran (or was looked up) and reported an error.</summary>
    Failed,
    /// <summary>The approval policy refused the call.</summary>
    Denied,
    /// <summary>The tool isn't in the skill's allowed-tools list.</summary>
    NotPermitted
}

/// <summary>
/// Record of a tool call during execution.
/// </summary>
public class ToolCallRecord
{
    public string ToolName { get; init; } = string.Empty;
    public string Arguments { get; init; } = string.Empty;

    /// <summary>
    /// Preview of the result (first 200 characters). The model receives the full result.
    /// </summary>
    public string Result { get; init; } = string.Empty;

    /// <summary>
    /// Full length of the result in characters, as sent to the model.
    /// </summary>
    public int ResultLength { get; init; }

    public ToolCallOutcome Outcome { get; init; } = ToolCallOutcome.Succeeded;

    public bool IsError => Outcome != ToolCallOutcome.Succeeded;
}

/// <summary>
/// Service that orchestrates skill execution with LLM and MCP tools.
/// </summary>
public interface ISkillExecutor
{
    /// <summary>
    /// Executes a skill with the given user input.
    /// </summary>
    /// <param name="skill">The skill to execute.</param>
    /// <param name="userInput">The user's input/request.</param>
    /// <param name="maxTurns">Maximum number of LLM turns (to prevent infinite loops).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The execution result.</returns>
    Task<SkillExecutionResult> ExecuteAsync(
        SkillDefinition skill,
        string userInput,
        int maxTurns = 10,
        CancellationToken cancellationToken = default);
}

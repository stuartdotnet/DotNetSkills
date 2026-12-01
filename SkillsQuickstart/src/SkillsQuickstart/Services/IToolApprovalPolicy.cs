namespace SkillsQuickstart.Services;

/// <summary>
/// A tool call the model has requested, waiting for a decision.
/// </summary>
public record ToolApprovalRequest(string SkillId, string ToolName, string ArgumentsJson);

/// <summary>
/// Decides whether a requested tool call may run. Called after the skill's allowed-tools
/// check and before the call reaches the MCP server.
/// </summary>
public interface IToolApprovalPolicy
{
    Task<bool> ApproveAsync(ToolApprovalRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Approves everything. Use for tests or fully trusted, read-only tool sets.
/// </summary>
public sealed class AllowAllToolApprovalPolicy : IToolApprovalPolicy
{
    public Task<bool> ApproveAsync(ToolApprovalRequest request, CancellationToken cancellationToken = default)
        => Task.FromResult(true);
}

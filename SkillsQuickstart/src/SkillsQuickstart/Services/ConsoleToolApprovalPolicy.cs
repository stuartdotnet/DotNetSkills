using Microsoft.Extensions.Options;
using SkillsQuickstart.Config;
using Spectre.Console;

namespace SkillsQuickstart.Services;

/// <summary>
/// Auto-approves tools on the configured list and asks at the console for everything else.
/// </summary>
public class ConsoleToolApprovalPolicy : IToolApprovalPolicy
{
    private readonly ToolApprovalConfig _config;

    public ConsoleToolApprovalPolicy(IOptions<ToolApprovalConfig> config)
    {
        _config = config.Value;
    }

    public Task<bool> ApproveAsync(ToolApprovalRequest request, CancellationToken cancellationToken = default)
    {
        if (!_config.Enabled || IsAutoApproved(request.ToolName, _config.AutoApprove))
        {
            return Task.FromResult(true);
        }

        var args = request.ArgumentsJson.Length > 300
            ? request.ArgumentsJson[..300] + "..."
            : request.ArgumentsJson;

        AnsiConsole.MarkupLine($"    [yellow]Approval needed[/] for [bold]{Markup.Escape(request.ToolName)}[/]");
        AnsiConsole.MarkupLine($"    [dim]{Markup.Escape(args)}[/]");

        var approved = AnsiConsole.Confirm("    Allow this tool call?", defaultValue: false);
        return Task.FromResult(approved);
    }

    /// <summary>
    /// True when the tool name matches an entry exactly, or matches a prefix entry ending in '*'.
    /// </summary>
    public static bool IsAutoApproved(string toolName, IEnumerable<string> autoApprove)
    {
        foreach (var entry in autoApprove)
        {
            if (entry.EndsWith('*'))
            {
                if (toolName.StartsWith(entry[..^1], StringComparison.Ordinal))
                    return true;
            }
            else if (string.Equals(entry, toolName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

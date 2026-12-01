using System.Text.Json;
using OpenAI.Chat;
using SkillsCore.Models;
using SkillsCore.Services;

namespace SkillsQuickstart.Services;

/// <summary>
/// Orchestrates skill execution by coordinating between:
/// - Skill instructions (system prompt)
/// - Azure OpenAI (LLM for reasoning)
/// - MCP servers (tool execution)
///
/// Flow: User Input → LLM (with skill instructions) → Tool Calls → MCP → Results → LLM → Final Response
/// </summary>
/// <remarks>
/// Hardened version. Compared with the original quickstart, this executor:
/// - reports the real finish reason instead of falling through to "maximum turns"
/// - offers each skill only the tools in its allowed-tools frontmatter
/// - records which tool calls failed, so Success = true can't hide a broken tool
/// - gives the model a read_skill_resource tool for the files it is told about
/// - asks an approval policy before any MCP tool runs
/// - totals token usage across turns
/// </remarks>
public class SkillExecutor : ISkillExecutor
{
    /// <summary>
    /// Name of the built-in tool that reads a file bundled with the running skill.
    /// </summary>
    public const string ReadSkillResourceToolName = "read_skill_resource";

    /// <summary>
    /// Resource content beyond this many characters is truncated before it reaches the model.
    /// </summary>
    public const int MaxResourceCharacters = 32_000;

    private readonly IAzureOpenAIService _openAIService;
    private readonly IMcpClientService _mcpClientService;
    private readonly ISkillLoader _skillLoader;
    private readonly IToolApprovalPolicy _approvalPolicy;

    public SkillExecutor(
        IAzureOpenAIService openAIService,
        IMcpClientService mcpClientService,
        ISkillLoader skillLoader,
        IToolApprovalPolicy approvalPolicy)
    {
        _openAIService = openAIService;
        _mcpClientService = mcpClientService;
        _skillLoader = skillLoader;
        _approvalPolicy = approvalPolicy;
    }

    /// <summary>
    /// Executes a skill with the given user input.
    /// </summary>
    public async Task<SkillExecutionResult> ExecuteAsync(
        SkillDefinition skill,
        string userInput,
        int maxTurns = 10,
        CancellationToken cancellationToken = default)
    {
        var toolCallRecords = new List<ToolCallRecord>();
        var turnCount = 0;
        var inputTokens = 0;
        var outputTokens = 0;

        SkillExecutionResult Fail(string error, string response = "", ChatFinishReason? finishReason = null) => new()
        {
            Response = response,
            TurnCount = turnCount,
            ToolCalls = toolCallRecords,
            Success = false,
            Error = error,
            FinishReason = finishReason?.ToString(),
            InputTokens = inputTokens,
            OutputTokens = outputTokens
        };

        try
        {
            // Build the system prompt from skill instructions
            var systemPrompt = BuildSystemPrompt(skill);

            // Initialize conversation with system prompt and user input
            var messages = new List<ChatMessage>
            {
                new SystemChatMessage(systemPrompt),
                new UserChatMessage(userInput)
            };

            // Only offer the tools this skill is allowed to use
            var tools = SelectTools(_mcpClientService.GetAvailableTools(), skill);
            var allowedToolNames = tools.Select(t => t.FunctionName).ToHashSet(StringComparer.Ordinal);
            Console.WriteLine($"  Available tools: {tools.Count}" +
                              (skill.AllowedTools != null ? " (restricted by allowed-tools)" : ""));

            // Orchestration loop: call LLM, execute tools, repeat until done
            while (turnCount < maxTurns)
            {
                turnCount++;
                Console.WriteLine($"\n  Turn {turnCount}:");

                // Call Azure OpenAI
                var result = await _openAIService.GetCompletionAsync(messages, tools, cancellationToken);
                inputTokens += result.InputTokens;
                outputTokens += result.OutputTokens;

                // If the model wants to call tools, execute them
                if (result.HasToolCalls)
                {
                    Console.WriteLine($"    LLM requested {result.ToolCalls.Count} tool call(s)");

                    // Add assistant message with tool calls to history
                    messages.Add(new AssistantChatMessage(result.ToolCalls));

                    // Execute each tool call
                    foreach (var toolCall in result.ToolCalls)
                    {
                        var arguments = toolCall.FunctionArguments.ToString();
                        Console.WriteLine($"    Executing: {toolCall.FunctionName}");

                        var (toolResult, outcome) = await RunToolCallAsync(
                            skill, toolCall.FunctionName, arguments, allowedToolNames, cancellationToken);

                        toolCallRecords.Add(new ToolCallRecord
                        {
                            ToolName = toolCall.FunctionName,
                            Arguments = arguments,
                            Result = toolResult.Length > 200 ? toolResult[..200] + "..." : toolResult,
                            ResultLength = toolResult.Length,
                            Outcome = outcome
                        });

                        // Add tool result to conversation (the full result, not the preview)
                        messages.Add(new ToolChatMessage(toolCall.Id, toolResult));

                        var label = outcome == ToolCallOutcome.Succeeded ? "Result" : outcome.ToString();
                        Console.WriteLine($"    {label}: {(toolResult.Length > 100 ? toolResult[..100] + "..." : toolResult)}");
                    }

                    // Continue the loop to let the LLM process tool results
                    continue;
                }

                // No tool calls - we have a final response
                if (result.FinishReason == ChatFinishReason.Stop)
                {
                    Console.WriteLine($"    LLM finished with response");

                    return new SkillExecutionResult
                    {
                        Response = result.TextResponse ?? string.Empty,
                        TurnCount = turnCount,
                        ToolCalls = toolCallRecords,
                        Success = true,
                        FinishReason = result.FinishReason.ToString(),
                        InputTokens = inputTokens,
                        OutputTokens = outputTokens
                    };
                }

                // Anything else is a failure with its own cause. Report that cause.
                // (The original code broke out of the loop here and returned "Maximum turns exceeded".)
                Console.WriteLine($"    Unexpected finish reason: {result.FinishReason}");
                return Fail(DescribeFinishReason(result.FinishReason), result.TextResponse ?? string.Empty, result.FinishReason);
            }

            // Max turns reached
            return Fail(
                $"Maximum turns exceeded ({maxTurns}). The model kept requesting tools; " +
                "check that the skill's instructions say what a finished answer looks like.",
                "Execution stopped: maximum turns reached.");
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    /// <summary>
    /// Filters the connected tools to the skill's allowed-tools list and adds
    /// read_skill_resource when the skill has bundled files.
    /// </summary>
    public static IReadOnlyList<ChatTool> SelectTools(IReadOnlyList<ChatTool> available, SkillDefinition skill)
    {
        var tools = skill.AllowedTools == null
            ? available.ToList()
            : available.Where(t => skill.AllowedTools.Contains(t.FunctionName, StringComparer.Ordinal)).ToList();

        if (skill.TotalResourceCount > 0)
        {
            tools.Add(CreateReadSkillResourceTool(skill));
        }

        return tools;
    }

    private async Task<(string Result, ToolCallOutcome Outcome)> RunToolCallAsync(
        SkillDefinition skill,
        string toolName,
        string arguments,
        IReadOnlySet<string> allowedToolNames,
        CancellationToken cancellationToken)
    {
        // The model can name any tool, including ones it was never offered
        if (!allowedToolNames.Contains(toolName))
        {
            return ($"Error: tool '{toolName}' is not available to the '{skill.Id}' skill. " +
                    $"Available tools: {string.Join(", ", allowedToolNames)}.",
                    ToolCallOutcome.NotPermitted);
        }

        // Built-in, read-only, scoped to the skill's own folder: no approval needed
        if (toolName == ReadSkillResourceToolName)
        {
            var resource = await ReadSkillResourceAsync(skill, arguments, cancellationToken);
            return (resource.Content, resource.IsError ? ToolCallOutcome.Failed : ToolCallOutcome.Succeeded);
        }

        var approved = await _approvalPolicy.ApproveAsync(
            new ToolApprovalRequest(skill.Id, toolName, arguments), cancellationToken);

        if (!approved)
        {
            return ($"Error: the user denied the call to '{toolName}'. Do not retry it. " +
                    "Continue without it, or explain what you could not do.",
                    ToolCallOutcome.Denied);
        }

        var toolResult = await _mcpClientService.ExecuteToolAsync(toolName, arguments, cancellationToken);
        return (toolResult.Content, toolResult.IsError ? ToolCallOutcome.Failed : ToolCallOutcome.Succeeded);
    }

    /// <summary>
    /// Reads a resource bundled with the skill. Only paths in the skill's own resource
    /// inventory are accepted, so the model can't use this to read arbitrary files.
    /// </summary>
    private async Task<ToolExecutionResult> ReadSkillResourceAsync(
        SkillDefinition skill, string argumentsJson, CancellationToken cancellationToken)
    {
        string? path = null;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);
            if (doc.RootElement.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String)
                path = p.GetString();
        }
        catch (JsonException)
        {
            // fall through to the missing-path error
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return ToolExecutionResult.Error("Error: read_skill_resource needs a 'path' argument.");
        }

        var normalised = path.Replace('\\', '/').TrimStart('.', '/');
        var resource = skill.AllResources.FirstOrDefault(r =>
            string.Equals(r.RelativePath.Replace('\\', '/'), normalised, StringComparison.OrdinalIgnoreCase));

        if (resource == null)
        {
            var known = string.Join(", ", skill.AllResources.Select(r => r.RelativePath.Replace('\\', '/')));
            return ToolExecutionResult.Error($"Error: '{path}' is not a resource of this skill. Known resources: {known}.");
        }

        var content = await _skillLoader.LoadResourceContentAsync(resource, cancellationToken);
        if (content == null)
        {
            return ToolExecutionResult.Error($"Error: resource '{path}' could not be read.");
        }

        return ToolExecutionResult.Ok(content.Length > MaxResourceCharacters
            ? content[..MaxResourceCharacters] + $"\n\n[truncated: {content.Length} characters in total]"
            : content);
    }

    private static ChatTool CreateReadSkillResourceTool(SkillDefinition skill)
    {
        var paths = skill.AllResources.Select(r => r.RelativePath.Replace('\\', '/')).ToList();

        var schema = JsonSerializer.Serialize(new
        {
            type = "object",
            properties = new
            {
                path = new
                {
                    type = "string",
                    description = "Relative path of the resource, as listed under Available Resources.",
                    @enum = paths
                }
            },
            required = new[] { "path" }
        });

        return ChatTool.CreateFunctionTool(
            functionName: ReadSkillResourceToolName,
            functionDescription: "Reads the contents of a file bundled with the current skill " +
                                 "(templates, references, scripts, assets). Read-only.",
            functionParameters: BinaryData.FromString(schema));
    }

    private static string DescribeFinishReason(ChatFinishReason? reason) => reason switch
    {
        ChatFinishReason.Length =>
            "Response truncated at the output token limit (AzureOpenAI:MaxTokens). " +
            "Raise the limit or tighten the skill's output format.",
        ChatFinishReason.ContentFilter =>
            "Response blocked by the Azure OpenAI content filter.",
        null =>
            "Model returned no finish reason.",
        _ =>
            $"Model stopped with unexpected finish reason: {reason}."
    };

    /// <summary>
    /// Builds the system prompt from skill definition.
    /// </summary>
    private static string BuildSystemPrompt(SkillDefinition skill)
    {
        var prompt = new System.Text.StringBuilder();

        prompt.AppendLine($"# {skill.Name}");
        prompt.AppendLine();
        prompt.AppendLine(skill.Description);
        prompt.AppendLine();

        if (!string.IsNullOrEmpty(skill.Instructions))
        {
            prompt.AppendLine("## Instructions");
            prompt.AppendLine();
            prompt.AppendLine(skill.Instructions);
        }

        // Add context about available resources
        if (skill.TotalResourceCount > 0)
        {
            prompt.AppendLine();
            prompt.AppendLine("## Available Resources");
            prompt.AppendLine();
            prompt.AppendLine($"The following resources are bundled with this skill. " +
                              $"Use the {ReadSkillResourceToolName} tool to read any of them:");

            foreach (var resource in skill.AllResources)
            {
                prompt.AppendLine($"- {resource.ResourceType}: {resource.RelativePath.Replace('\\', '/')}");
            }
        }

        return prompt.ToString();
    }
}

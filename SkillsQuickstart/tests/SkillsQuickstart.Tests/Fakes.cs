using OpenAI.Chat;
using SkillsQuickstart.Services;

namespace SkillsQuickstart.Tests;

/// <summary>
/// Plays back scripted model responses and records what the executor sent.
/// </summary>
internal sealed class ScriptedModel : IAzureOpenAIService
{
    private readonly Queue<ChatCompletionResult> _responses;
    private readonly Func<ChatCompletionResult>? _repeat;

    public List<List<ChatMessage>> MessagesPerCall { get; } = new();
    public List<List<string>> ToolNamesPerCall { get; } = new();

    public ScriptedModel(params ChatCompletionResult[] responses)
    {
        _responses = new Queue<ChatCompletionResult>(responses);
    }

    /// <summary>Returns the same response forever (for max-turns tests).</summary>
    public ScriptedModel(Func<ChatCompletionResult> repeat)
    {
        _responses = new Queue<ChatCompletionResult>();
        _repeat = repeat;
    }

    public Task<ChatCompletionResult> GetCompletionAsync(
        IEnumerable<ChatMessage> messages,
        IEnumerable<ChatTool>? tools = null,
        CancellationToken cancellationToken = default)
    {
        MessagesPerCall.Add(messages.ToList());
        ToolNamesPerCall.Add(tools?.Select(t => t.FunctionName).ToList() ?? new List<string>());

        if (_responses.Count > 0) return Task.FromResult(_responses.Dequeue());
        if (_repeat != null) return Task.FromResult(_repeat());
        throw new InvalidOperationException("Scripted model ran out of responses.");
    }

    public static ChatCompletionResult Text(string text, ChatFinishReason reason = ChatFinishReason.Stop,
        int inputTokens = 0, int outputTokens = 0) => new()
    {
        TextResponse = text,
        FinishReason = reason,
        InputTokens = inputTokens,
        OutputTokens = outputTokens
    };

    public static ChatCompletionResult CallTool(string name, string argumentsJson = "{}", string id = "call_1",
        int inputTokens = 0, int outputTokens = 0) => new()
    {
        ToolCalls = new[] { ChatToolCall.CreateFunctionToolCall(id, name, BinaryData.FromString(argumentsJson)) },
        FinishReason = ChatFinishReason.ToolCalls,
        InputTokens = inputTokens,
        OutputTokens = outputTokens
    };
}

/// <summary>
/// An MCP client with a fixed set of tools and canned results.
/// </summary>
internal sealed class FakeMcpClient : IMcpClientService
{
    private readonly Dictionary<string, ToolExecutionResult> _results;

    public List<string> Executed { get; } = new();

    public FakeMcpClient(Dictionary<string, ToolExecutionResult> results)
    {
        _results = results;
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public IReadOnlyList<ChatTool> GetAvailableTools() => _results.Keys
        .Select(name => ChatTool.CreateFunctionTool(name, $"Fake {name}", BinaryData.FromString("{}")))
        .ToList();

    public Task<ToolExecutionResult> ExecuteToolAsync(string toolName, string argumentsJson, CancellationToken cancellationToken = default)
    {
        Executed.Add(toolName);
        return Task.FromResult(_results[toolName]);
    }

    public IReadOnlyList<string> GetConnectedServerNames() => new[] { "fake" };
    public IReadOnlyList<string> Warnings => Array.Empty<string>();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FixedApproval : IToolApprovalPolicy
{
    private readonly bool _answer;
    public List<string> Asked { get; } = new();
    public FixedApproval(bool answer) => _answer = answer;

    public Task<bool> ApproveAsync(ToolApprovalRequest request, CancellationToken cancellationToken = default)
    {
        Asked.Add(request.ToolName);
        return Task.FromResult(_answer);
    }
}

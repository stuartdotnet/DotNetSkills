using OpenAI.Chat;
using SkillsQuickstart.Services;

namespace SkillsQuickstart.Tests;

public class SkillExecutorTests : IDisposable
{
    private readonly SkillFolder _skills = new();

    public void Dispose() => _skills.Dispose();

    private SkillExecutor Executor(ScriptedModel model, FakeMcpClient? mcp = null, IToolApprovalPolicy? approval = null)
        => new(model, mcp ?? new FakeMcpClient(new()), _skills.Loader, approval ?? new AllowAllToolApprovalPolicy());

    private static FakeMcpClient Tools(params string[] names)
        => new(names.ToDictionary(n => n, n => ToolExecutionResult.Ok($"{n} output")));

    // ── Finish reasons ─────────────────────────────────────────────────────

    [Fact]
    public async Task Truncated_response_reports_truncation_not_max_turns()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md()).LoadAsync("s");
        var model = new ScriptedModel(ScriptedModel.Text("half an answ", ChatFinishReason.Length));

        var result = await Executor(model).ExecuteAsync(skill, "go");

        Assert.False(result.Success);
        Assert.Equal(1, result.TurnCount);
        Assert.Equal("Length", result.FinishReason);
        Assert.Contains("truncated", result.Error);
        Assert.DoesNotContain("Maximum turns", result.Error);
        Assert.Equal("half an answ", result.Response);
    }

    [Fact]
    public async Task Content_filter_is_reported_as_content_filter()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md()).LoadAsync("s");
        var model = new ScriptedModel(ScriptedModel.Text("", ChatFinishReason.ContentFilter));

        var result = await Executor(model).ExecuteAsync(skill, "go");

        Assert.False(result.Success);
        Assert.Contains("content filter", result.Error);
    }

    [Fact]
    public async Task Real_max_turns_is_still_reported_as_max_turns()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md()).LoadAsync("s");
        var model = new ScriptedModel(() => ScriptedModel.CallTool("count_lines"));

        var result = await Executor(model, Tools("count_lines")).ExecuteAsync(skill, "go", maxTurns: 3);

        Assert.False(result.Success);
        Assert.Equal(3, result.TurnCount);
        Assert.Contains("Maximum turns exceeded (3)", result.Error);
    }

    // ── allowed-tools ──────────────────────────────────────────────────────

    [Fact]
    public async Task No_allowed_tools_field_offers_every_tool()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md()).LoadAsync("s");
        var model = new ScriptedModel(ScriptedModel.Text("done"));

        await Executor(model, Tools("a", "b", "c")).ExecuteAsync(skill, "go");

        Assert.Equal(new[] { "a", "b", "c" }, model.ToolNamesPerCall[0]);
    }

    [Fact]
    public async Task Allowed_tools_list_filters_what_the_model_sees()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md("allowed-tools:\n  - b\n")).LoadAsync("s");
        var model = new ScriptedModel(ScriptedModel.Text("done"));

        await Executor(model, Tools("a", "b", "c")).ExecuteAsync(skill, "go");

        Assert.Equal(new[] { "b" }, model.ToolNamesPerCall[0]);
    }

    [Fact]
    public async Task Empty_allowed_tools_offers_nothing()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md("allowed-tools: []\n")).LoadAsync("s");
        var model = new ScriptedModel(ScriptedModel.Text("done"));

        await Executor(model, Tools("a", "b")).ExecuteAsync(skill, "go");

        Assert.Empty(model.ToolNamesPerCall[0]);
    }

    [Fact]
    public async Task Model_calling_a_tool_it_was_not_offered_is_blocked_and_told_why()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md("allowed-tools:\n  - a\n")).LoadAsync("s");
        var mcp = Tools("a", "create_issue");
        var model = new ScriptedModel(ScriptedModel.CallTool("create_issue"), ScriptedModel.Text("done"));

        var result = await Executor(model, mcp).ExecuteAsync(skill, "go");

        Assert.Empty(mcp.Executed);
        Assert.Equal(ToolCallOutcome.NotPermitted, result.ToolCalls.Single().Outcome);
        var toolMessage = model.MessagesPerCall[1].OfType<ToolChatMessage>().Single();
        Assert.Contains("not available", toolMessage.Content[0].Text);
    }

    // ── Tool errors ────────────────────────────────────────────────────────

    [Fact]
    public async Task Tool_failure_is_recorded_even_when_the_run_succeeds()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md()).LoadAsync("s");
        var mcp = new FakeMcpClient(new() { ["search"] = ToolExecutionResult.Error("Error: rate limited") });
        var model = new ScriptedModel(ScriptedModel.CallTool("search"), ScriptedModel.Text("Here is my best guess."));

        var result = await Executor(model, mcp).ExecuteAsync(skill, "go");

        Assert.True(result.Success);
        Assert.True(result.CompletedWithToolErrors);
        Assert.Equal(1, result.ToolErrorCount);
        Assert.Equal(ToolCallOutcome.Failed, result.ToolCalls.Single().Outcome);
    }

    [Fact]
    public async Task Record_keeps_a_preview_but_the_model_gets_the_full_result()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md()).LoadAsync("s");
        var big = new string('x', 5_000);
        var mcp = new FakeMcpClient(new() { ["read"] = ToolExecutionResult.Ok(big) });
        var model = new ScriptedModel(ScriptedModel.CallTool("read"), ScriptedModel.Text("done"));

        var result = await Executor(model, mcp).ExecuteAsync(skill, "go");

        var record = result.ToolCalls.Single();
        Assert.Equal(5_000, record.ResultLength);
        Assert.True(record.Result.Length < 300);
        Assert.Equal(big, model.MessagesPerCall[1].OfType<ToolChatMessage>().Single().Content[0].Text);
    }

    // ── Approval ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Denied_tool_call_never_reaches_the_mcp_server()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md()).LoadAsync("s");
        var mcp = Tools("delete_repo");
        var approval = new FixedApproval(false);
        var model = new ScriptedModel(ScriptedModel.CallTool("delete_repo"), ScriptedModel.Text("ok, I won't"));

        var result = await Executor(model, mcp, approval).ExecuteAsync(skill, "go");

        Assert.Equal(new[] { "delete_repo" }, approval.Asked);
        Assert.Empty(mcp.Executed);
        Assert.Equal(ToolCallOutcome.Denied, result.ToolCalls.Single().Outcome);
    }

    [Fact]
    public async Task Approved_tool_call_runs()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md()).LoadAsync("s");
        var mcp = Tools("search");
        var model = new ScriptedModel(ScriptedModel.CallTool("search"), ScriptedModel.Text("done"));

        var result = await Executor(model, mcp, new FixedApproval(true)).ExecuteAsync(skill, "go");

        Assert.Equal(new[] { "search" }, mcp.Executed);
        Assert.False(result.CompletedWithToolErrors);
    }

    // ── read_skill_resource ────────────────────────────────────────────────

    [Fact]
    public async Task Skill_with_resources_gets_read_skill_resource_even_with_no_other_tools()
    {
        var skill = await _skills
            .WithSkill("s", SkillFolder.Md("allowed-tools: []\n"), ("references/rules.md", "Use PascalCase."))
            .LoadAsync("s");
        var model = new ScriptedModel(ScriptedModel.Text("done"));

        await Executor(model, Tools("a")).ExecuteAsync(skill, "go");

        Assert.Equal(new[] { SkillExecutor.ReadSkillResourceToolName }, model.ToolNamesPerCall[0]);
        var systemPrompt = model.MessagesPerCall[0].OfType<SystemChatMessage>().Single().Content[0].Text;
        Assert.Contains("references/rules.md", systemPrompt);
        Assert.Contains(SkillExecutor.ReadSkillResourceToolName, systemPrompt);
    }

    [Fact]
    public async Task Read_skill_resource_returns_the_file_and_skips_approval()
    {
        var skill = await _skills
            .WithSkill("s", SkillFolder.Md(), ("references/rules.md", "Use PascalCase."))
            .LoadAsync("s");
        var approval = new FixedApproval(false);
        var model = new ScriptedModel(
            ScriptedModel.CallTool(SkillExecutor.ReadSkillResourceToolName, """{"path":"references/rules.md"}"""),
            ScriptedModel.Text("done"));

        var result = await Executor(model, approval: approval).ExecuteAsync(skill, "go");

        Assert.Empty(approval.Asked);
        Assert.Equal(ToolCallOutcome.Succeeded, result.ToolCalls.Single().Outcome);
        Assert.Equal("Use PascalCase.", model.MessagesPerCall[1].OfType<ToolChatMessage>().Single().Content[0].Text);
    }

    [Theory]
    [InlineData("""{"path":"references/missing.md"}""")]
    [InlineData("""{"path":"../../../../etc/passwd"}""")]
    [InlineData("""{"path":"SKILL.md"}""")]
    [InlineData("""{}""")]
    [InlineData("not json")]
    public async Task Read_skill_resource_rejects_anything_outside_the_inventory(string args)
    {
        var skill = await _skills
            .WithSkill("s", SkillFolder.Md(), ("references/rules.md", "Use PascalCase."))
            .LoadAsync("s");
        var model = new ScriptedModel(
            ScriptedModel.CallTool(SkillExecutor.ReadSkillResourceToolName, args),
            ScriptedModel.Text("done"));

        var result = await Executor(model).ExecuteAsync(skill, "go");

        Assert.Equal(ToolCallOutcome.Failed, result.ToolCalls.Single().Outcome);
        Assert.StartsWith("Error", model.MessagesPerCall[1].OfType<ToolChatMessage>().Single().Content[0].Text);
    }

    // ── Tokens ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Token_usage_is_totalled_across_turns()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md()).LoadAsync("s");
        var model = new ScriptedModel(
            ScriptedModel.CallTool("a", inputTokens: 1_000, outputTokens: 20),
            ScriptedModel.Text("done", inputTokens: 3_000, outputTokens: 200));

        var result = await Executor(model, Tools("a")).ExecuteAsync(skill, "go");

        Assert.Equal(4_000, result.InputTokens);
        Assert.Equal(220, result.OutputTokens);
    }
}

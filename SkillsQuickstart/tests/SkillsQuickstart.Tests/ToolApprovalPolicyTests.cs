using Microsoft.Extensions.Options;
using SkillsQuickstart.Config;
using SkillsQuickstart.Services;

namespace SkillsQuickstart.Tests;

public class ToolApprovalPolicyTests
{
    [Theory]
    [InlineData("count_lines", true)]
    [InlineData("get_file_contents", true)]
    [InlineData("list_issues", true)]
    [InlineData("create_issue", false)]
    [InlineData("push_files", false)]
    [InlineData("count", false)]
    public void Auto_approve_matches_exact_names_and_star_prefixes(string tool, bool expected)
    {
        var list = new[] { "count_lines", "get_*", "list_*" };
        Assert.Equal(expected, ConsoleToolApprovalPolicy.IsAutoApproved(tool, list));
    }

    [Fact]
    public async Task Disabled_policy_approves_without_prompting()
    {
        var policy = new ConsoleToolApprovalPolicy(Options.Create(new ToolApprovalConfig { Enabled = false }));
        Assert.True(await policy.ApproveAsync(new ToolApprovalRequest("s", "push_files", "{}")));
    }
}

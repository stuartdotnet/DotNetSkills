namespace SkillsQuickstart.Tests;

public class SkillLoaderTests : IDisposable
{
    private readonly SkillFolder _skills = new();

    public void Dispose() => _skills.Dispose();

    [Fact]
    public async Task Invalid_yaml_is_reported_instead_of_silently_dropped()
    {
        _skills
            .WithSkill("good", SkillFolder.Md())
            .WithSkill("bad", "---\nname: Broken\ndescription: [unclosed\n---\n\nbody\n");

        var skills = await _skills.Loader.DiscoverSkillsAsync();

        Assert.Equal(new[] { "good" }, skills.Select(s => s.Id));
        var error = Assert.Single(_skills.Loader.LoadErrors);
        Assert.Contains(Path.Combine("bad", "SKILL.md"), error.FilePath);
        Assert.Contains("Invalid YAML", error.Reason);
    }

    [Fact]
    public async Task Missing_frontmatter_is_reported()
    {
        _skills.WithSkill("nofm", "# Just markdown\n\nNo frontmatter here.\n");

        await _skills.Loader.DiscoverSkillsAsync();

        Assert.Contains("No YAML frontmatter", Assert.Single(_skills.Loader.LoadErrors).Reason);
    }

    [Fact]
    public async Task Allowed_tools_absent_means_unrestricted()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md()).LoadAsync("s");
        Assert.Null(skill.AllowedTools);
    }

    [Fact]
    public async Task Allowed_tools_accepts_the_spec_space_separated_form()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md("allowed-tools: count_lines find_patterns\n")).LoadAsync("s");
        Assert.Equal(new[] { "count_lines", "find_patterns" }, skill.AllowedTools);
    }

    [Fact]
    public async Task Allowed_tools_accepts_a_yaml_list()
    {
        var skill = await _skills.WithSkill("s", SkillFolder.Md("allowed-tools:\n  - a\n  - b\n")).LoadAsync("s");
        Assert.Equal(new[] { "a", "b" }, skill.AllowedTools);
    }

    [Fact]
    public async Task Bundled_sample_skills_all_parse()
    {
        var samples = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "src", "SkillsQuickstart", "skills"));
        var loader = new SkillsCore.Services.SkillLoaderService(
            Microsoft.Extensions.Options.Options.Create(new SkillsCore.Config.SkillsConfig { BasePath = samples }));

        var skills = await loader.DiscoverSkillsAsync();

        Assert.Empty(loader.LoadErrors);
        Assert.Equal(3, skills.Count);
        var full = await loader.LoadSkillAsync("code-explainer");
        Assert.NotNull(full!.AllowedTools);
        Assert.Empty(full.AllowedTools!);
    }
}

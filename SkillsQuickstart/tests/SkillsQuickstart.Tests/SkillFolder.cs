using Microsoft.Extensions.Options;
using SkillsCore.Config;
using SkillsCore.Models;
using SkillsCore.Services;

namespace SkillsQuickstart.Tests;

/// <summary>
/// A temporary skills folder on disk, loaded with the real SkillLoaderService.
/// </summary>
internal sealed class SkillFolder : IDisposable
{
    public string BasePath { get; } = Path.Combine(Path.GetTempPath(), "skills-tests-" + Guid.NewGuid().ToString("N"));
    public SkillLoaderService Loader { get; }

    public SkillFolder()
    {
        Directory.CreateDirectory(BasePath);
        Loader = new SkillLoaderService(Options.Create(new SkillsConfig { BasePath = BasePath }));
    }

    public SkillFolder WithSkill(string id, string skillMd, params (string RelativePath, string Content)[] files)
    {
        var dir = Path.Combine(BasePath, id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "SKILL.md"), skillMd);
        foreach (var (relativePath, content) in files)
        {
            var full = Path.Combine(dir, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        return this;
    }

    public async Task<SkillDefinition> LoadAsync(string id)
        => await Loader.LoadSkillAsync(id) ?? throw new InvalidOperationException($"Skill '{id}' did not load.");

    public static string Md(string frontmatterExtra = "", string body = "Do the thing.") =>
        $"---\nname: Test Skill\ndescription: A test skill.\n{frontmatterExtra}---\n\n{body}\n";

    public void Dispose()
    {
        try { Directory.Delete(BasePath, recursive: true); } catch { /* best effort */ }
    }
}

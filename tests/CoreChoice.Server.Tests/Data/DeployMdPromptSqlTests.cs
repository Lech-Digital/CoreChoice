using System.Text.RegularExpressions;
using CoreChoice.Server.Data;
using FluentAssertions;

namespace CoreChoice.Server.Tests.Data;

/// <summary>
/// Guards against DEPLOY.md's promotion SQL drifting from what ContentSeed.cs actually seeds.
///
/// This is not a hypothetical risk: it already happened once. The version-2 promotion SQL was
/// generated from a temporary test's console output, that test was deleted, and along the way the
/// blank-line paragraph breaks ContentSeed.cs's templates carry were flattened to single newlines
/// in DEPLOY.md. Same version number, two different prompt texts — which is exactly the situation
/// README.md's prompt-versioning rule exists to prevent, because UsageLog.PromptVersion records
/// which version answered a request and that record is worthless if a version can mean two texts.
///
/// This test reads DEPLOY.md itself (never a copy, never a hand-normalised excerpt) and asserts
/// each persona's version-2 Template literal is byte-for-byte identical to what ContentSeed.cs
/// seeds. Full string equality on purpose — whitespace is the thing that drifted last time, so a
/// whitespace-insensitive comparison would not have caught it.
/// </summary>
public class DeployMdPromptSqlTests
{
    private const string DeployMdFileName = "DEPLOY.md";

    [Theory]
    [InlineData("devils-advocate")]
    [InlineData("warm-support")]
    [InlineData("pure-logic")]
    [InlineData("the-pragmatist")]
    [InlineData("the-long-view")]
    [InlineData("gut-check")]
    public async Task PromotionSql_ForEachPersona_ShouldMatchTheSeededTemplateExactly(string personaId)
    {
        // Arrange — the seeded template is the source of truth; DEPLOY.md must reproduce it exactly.
        await using var db = await TestDb.CreateAsync();
        await ContentSeed.SeedAsync(db.Factory);
        var seededTemplates = await TestDb.ActiveTemplatesByPersonaAsync(db.Factory);
        var deployMdText = ReadDeployMd();

        // Act
        var sqlTemplate = ExtractVersion2Template(deployMdText, personaId);

        // Assert
        seededTemplates.Should().ContainKey(personaId);
        sqlTemplate.Should().Be(seededTemplates[personaId]);
    }

    /// <summary>
    /// Finds and reads DEPLOY.md by walking up from the test assembly's own directory to the repo
    /// root. Throws — rather than letting the test skip or silently pass — if it cannot be found,
    /// because a guard that can quietly disable itself is not a guard.
    /// </summary>
    private static string ReadDeployMd()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, DeployMdFileName);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"Could not locate {DeployMdFileName} by walking up from {AppContext.BaseDirectory}. " +
            "This guard test must fail loudly rather than skip when it cannot find the file.");
    }

    private const string PromotionSectionHeading = "## Promoting the version 2 prompts";

    /// <summary>
    /// Pulls the raw SQL string-literal contents of the version-2 <c>Template</c> column for one
    /// persona out of DEPLOY.md's promotion SQL, and un-escapes SQLite's doubled single quotes.
    ///
    /// Scoped to the "Promoting the version 2 prompts" section specifically — DEPLOY.md also has
    /// an earlier, unrelated "Changing a prompt without a release" section that shows a one-off
    /// example INSERT with a literal placeholder Template of '&lt;new template&gt;', which must
    /// not be picked up here.
    /// </summary>
    private static string ExtractVersion2Template(string deployMdText, string personaId)
    {
        var sectionStart = deployMdText.IndexOf(PromotionSectionHeading, StringComparison.Ordinal);
        sectionStart.Should().BeGreaterThanOrEqualTo(0,
            $"DEPLOY.md should contain a '{PromotionSectionHeading}' section");
        var promotionSection = deployMdText[sectionStart..];

        var pattern = $@"VALUES\s*\(\s*'{Regex.Escape(personaId)}'\s*,\s*2\s*,\s*'(?<template>.*?)'\s*,\s*1\s*,\s*strftime\(";
        var match = Regex.Match(promotionSection, pattern, RegexOptions.Singleline);

        match.Success.Should().BeTrue(
            $"the promotion section of DEPLOY.md should contain a version-2 INSERT for persona " +
            $"'{personaId}' with a recognisable 'VALUES (...)' shape");

        return match.Groups["template"].Value.Replace("''", "'");
    }
}

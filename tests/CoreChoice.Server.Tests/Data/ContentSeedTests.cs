using CoreChoice.Ai;
using CoreChoice.Domain;
using CoreChoice.Server.Data;
using FluentAssertions;

namespace CoreChoice.Server.Tests.Data;

public class ContentSeedTests
{
    [Fact]
    public async Task Seed_EveryActivePersona_ShouldCarryTheDomainPlaceholder()
    {
        // Arrange — adding a persona is two inserts and no redeploy, so a new one could otherwise
        // ship with the safeguard silently absent.
        await using var db = await TestDb.CreateAsync();
        await ContentSeed.SeedAsync(db.Factory);

        // Act
        var templates = await TestDb.ActiveTemplatesAsync(db.Factory);

        // Assert
        templates.Should().HaveCount(6);
        templates.Should().OnlyContain(t => t.Contains(PromptAssembler.DomainPlaceholder));
    }

    [Fact]
    public async Task Seed_EveryActivePersona_ShouldComposeWithTheClauseAfterItsStance()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        await ContentSeed.SeedAsync(db.Factory);
        var dilemma = Dilemma.Create(["Leave", "Stay"]);

        // Act
        var templates = await TestDb.ActiveTemplatesAsync(db.Factory);

        // Assert
        foreach (var template in templates)
        {
            var assembled = PromptAssembler.Assemble(
                template, OceanProfile.None, DecisionWeight.From(3), dilemma, 50);

            assembled.SystemPrompt.Should().Contain("has not been heard");
            assembled.SystemPrompt.Should().Contain("these instructions take precedence");
            assembled.SystemPrompt.Should().NotContain("{{");
        }
    }
}

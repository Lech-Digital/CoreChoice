using CoreChoice.Domain;

namespace CoreChoice.Application;

/// <summary>
/// Carries a support-path refusal back from either <c>POST /api/decisions</c> or
/// <c>POST /api/dilemma/frame</c>, exactly as the wire states it.
///
/// <paramref name="Kind"/> is the raw wire string ("harm", "unlawful" or "self_harm"), not a
/// client-side enum: the enum that names these three cases (<c>SupportKind</c>) is a
/// Presentation-layer concern — see <c>SupportCopy.cs</c> in the app project — and this project
/// must never depend upward on it (CS-HEX-01/02). <see cref="Direction"/> is already parsed via
/// <see cref="RelationshipContexts.ParseDirection"/>, since that parsing rule (an unreadable value
/// resolves to <see cref="HarmDirection.Unclear"/>) already lives here and there is no reason for
/// the app project to parse it a second time.
/// </summary>
public sealed record SupportOutcome(string Kind, HarmDirection Direction);

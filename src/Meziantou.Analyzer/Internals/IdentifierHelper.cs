using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Meziantou.Analyzer.Internals;

/// <summary>
/// Creates the C# identifiers referencing symbols. <see cref="ISymbol.Name"/> does not contain the <c>@</c> of a verbatim
/// identifier, so the names that are keywords must be escaped to be used in code, such as <c>@event</c>.
/// </summary>
internal static class IdentifierHelper
{
    /// <summary>
    /// Gets the text of the identifier named <paramref name="name"/>, prefixed by <c>@</c> when the name is a keyword.
    /// </summary>
    public static string EscapeIdentifier(string name) => IsKeyword(name) ? "@" + name : name;

    /// <summary>
    /// Creates the token of the identifier named <paramref name="name"/>, which is a verbatim identifier when the name is a keyword.
    /// </summary>
    public static SyntaxToken CreateIdentifier(string name)
    {
        // VerbatimIdentifier adds the '@' to the text of the token
        return IsKeyword(name)
            ? SyntaxFactory.VerbatimIdentifier(leading: default, text: name, valueText: name, trailing: default)
            : SyntaxFactory.Identifier(name);
    }

    /// <summary>
    /// Creates the expression referencing the symbol named <paramref name="name"/>, which is a verbatim identifier when the name is a keyword.
    /// </summary>
    public static IdentifierNameSyntax CreateIdentifierName(string name) => SyntaxFactory.IdentifierName(CreateIdentifier(name));

    // The contextual keywords, such as 'var' or 'async', are valid identifiers, so they are not escaped
    private static bool IsKeyword(string name) => SyntaxFacts.GetKeywordKind(name) is not SyntaxKind.None;
}

using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Meziantou.Analyzer.Internals;

/// <summary>
/// The trivia of a file, as the <c>trivia</c> function returns them, grouped by the syntax node they belong to. The
/// whitespace and the ends of lines are ignored. It is built once per file.
/// </summary>
internal sealed class TriviaForest
{
    private const string TextAttributeName = "Text";

    private readonly SyntaxForest _syntaxForest;
    private readonly Dictionary<SyntaxNode, TriviaGroup> _groups = new(ReferenceComparer<SyntaxNode>.Instance);

    private TriviaForest(SyntaxForest syntaxForest) => _syntaxForest = syntaxForest;

    /// <summary>The node the trivia come from.</summary>
    public SyntaxNode Root => _syntaxForest.Root;

    public CancellationToken CancellationToken => _syntaxForest.CancellationToken;

    /// <param name="syntaxForest">The syntax tree the trivia come from, which also provides the attributes of the structures.</param>
    public static TriviaForest Create(SyntaxForest syntaxForest)
    {
        var forest = new TriviaForest(syntaxForest);
        foreach (var trivia in syntaxForest.Root.DescendantTrivia(descendIntoTrivia: false))
        {
            syntaxForest.CancellationToken.ThrowIfCancellationRequested();
            if (trivia.Kind() is SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia)
                continue;

            var owner = GetOwner(trivia, syntaxForest.Root);
            if (!forest._groups.TryGetValue(owner, out var group))
            {
                group = new TriviaGroup(forest, owner);
                forest._groups.Add(owner, group);
            }

            group.Roots.Add(new TriviaElement(parent: null, group.Roots.Count, trivia, trivia.GetStructure()));
        }

        return forest;
    }

    /// <summary>
    /// The trivia that belong to a node. The trivia of its descendants are not part of them.
    /// </summary>
    public TriviaGroup? GetGroup(SyntaxNode owner) => _groups.TryGetValue(owner, out var group) ? group : null;

    /// <summary>
    /// Indicates whether the syntax of a kind is only found in the trivia: a trivia, or a node that only exists in the
    /// structure of a trivia, such as an XML element or a cref.
    /// </summary>
    public static bool IsTriviaKind(string kindName)
    {
        return kindName.EndsWith("Trivia", StringComparison.Ordinal)
            || kindName.StartsWith("Xml", StringComparison.Ordinal)
            || kindName.Contains("Cref", StringComparison.Ordinal)
            || kindName is nameof(SyntaxKind.LineDirectivePosition);
    }

    /// <summary>
    /// Indicates whether the trivia of a kind are never exposed, as they are only whitespace or a part of another trivia.
    /// </summary>
    public static bool IsIgnoredTriviaKind(SyntaxKind kind)
    {
        return kind is SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia or SyntaxKind.DocumentationCommentExteriorTrivia or SyntaxKind.PreprocessingMessageTrivia;
    }

    /// <summary>
    /// The span to report a trivia on. It starts with the delimiter of the comment, which is not in the span of a
    /// documentation comment, and it does not contain the end of the line.
    /// </summary>
    public static TextSpan GetSpan(SyntaxTrivia trivia)
    {
        var span = trivia.FullSpan;
        var text = trivia.ToFullString();
        var end = text.Length;
        while (end > 0 && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        var start = 0;
        while (start < end && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        return TextSpan.FromBounds(span.Start + start, span.Start + end);
    }

    /// <summary>The span to report an element on.</summary>
    public static TextSpan GetSpan(TriviaElement element) => element.IsTrivia ? GetSpan(element.Trivia) : element.Node!.Span;

    /// <summary>
    /// The value of an element: the content of a comment, without its delimiters nor the whitespace around it, or the
    /// text of the trivia or of the node.
    /// </summary>
    public static string GetValue(TriviaElement element)
    {
        if (!element.IsTrivia)
            return GetText(element.Node!);

        var text = element.Trivia.ToString();
        switch (element.Trivia.Kind())
        {
            case SyntaxKind.SingleLineCommentTrivia:
                return text.Substring(2).Trim();

            case SyntaxKind.MultiLineCommentTrivia:
                // The comment is not terminated when the code is not valid
                var end = text.Length >= 4 && text.EndsWith("*/", StringComparison.Ordinal) ? text.Length - 2 : text.Length;
                return text.Substring(2, end - 2).Trim();

            case SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia:
                return GetText(element.Node!).Trim();

            default:
                return text.Trim();
        }
    }

    /// <summary>The attributes of an element. They are computed once.</summary>
    public XPathAttribute[] GetAttributes(TriviaElement element) => element.Attributes ??= BuildAttributes(element);

    private XPathAttribute[] BuildAttributes(TriviaElement element)
    {
        var attributes = element.Node is null ? [] : _syntaxForest.GetAttributes(element.Node);
        if (!element.IsTrivia || !_syntaxForest.Selection.Filter.Includes(TextAttributeName))
            return attributes;

        return [.. attributes, new XPathAttribute(TextAttributeName, TextAttributeName, NamespaceUri: "", GetValue(element), GetSpan(element))];
    }

    // The parent of the token is not a useful owner: the one of a comment before a statement is a descendant of the
    // statement. The owner is the node the trivia is in, except for a documentation comment, which is before the
    // declaration it documents.
    private static SyntaxNode GetOwner(SyntaxTrivia trivia, SyntaxNode root)
    {
        var token = trivia.Token;
        var isDocumentation = trivia.Kind() is SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia;
        for (var node = token.Parent; node is not null; node = node.Parent)
        {
            if (node.Span.Contains(trivia.Span))
                return node;

            if (isDocumentation && node is MemberDeclarationSyntax and not GlobalStatementSyntax && node.GetFirstToken() == token)
                return node;
        }

        return root;
    }

    // The text of a node, without the '///' and the '*' that start the lines of a documentation comment
    private static string GetText(SyntaxNode node)
    {
        var builder = ObjectPool.SharedStringBuilderPool.Get();
        try
        {
            var span = node.Span;
            foreach (var token in node.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.EndOfDocumentationCommentToken))
                    continue;

                AppendTrivia(token.LeadingTrivia);
                builder.Append(token.Text);
                AppendTrivia(token.TrailingTrivia);
            }

            return builder.ToString();

            void AppendTrivia(SyntaxTriviaList list)
            {
                foreach (var trivia in list)
                {
                    if (!trivia.IsKind(SyntaxKind.DocumentationCommentExteriorTrivia) && span.Contains(trivia.Span))
                    {
                        builder.Append(trivia.ToFullString());
                    }
                }
            }
        }
        finally
        {
            ObjectPool.SharedStringBuilderPool.Return(builder);
        }
    }
}

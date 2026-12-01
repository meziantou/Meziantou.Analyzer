namespace Meziantou.Analyzer.Internals;

/// <summary>
/// An element of a <see cref="TriviaForest"/>: a trivia, such as a comment or a directive, or a node of the structure
/// of a trivia, such as an XML element of a documentation comment.
/// </summary>
internal sealed class TriviaElement(TriviaElement? parent, int indexInParent, SyntaxTrivia trivia, SyntaxNode? node)
{
    private TriviaElement[]? _children;

    public TriviaElement? Parent { get; } = parent;

    public int IndexInParent { get; } = indexInParent;

    /// <summary>The trivia, or the trivia that contains the node.</summary>
    public SyntaxTrivia Trivia { get; } = trivia;

    /// <summary>The node of the structure, or the structure of the trivia. It is null when the trivia has no structure.</summary>
    public SyntaxNode? Node { get; } = node;

    /// <summary>Indicates whether the element is the trivia itself, and not a node of its structure.</summary>
    public bool IsTrivia => Parent is null;

    /// <summary>The child nodes of the structure. Most of the queries do not select them, so they are created on demand.</summary>
    public TriviaElement[] Children => _children ??= CreateChildren();

    internal XPathAttribute[]? Attributes { get; set; }

    private TriviaElement[] CreateChildren()
    {
        if (Node is null)
            return [];

        var children = new List<TriviaElement>();
        foreach (var child in Node.ChildNodes())
        {
            children.Add(new TriviaElement(this, children.Count, Trivia, child));
        }

        return children.Count is 0 ? [] : [.. children];
    }
}

namespace Meziantou.Analyzer.Internals;

/// <summary>
/// The trivia that belong to a syntax node, in the order of the source. They are the siblings of a same document.
/// </summary>
internal sealed class TriviaGroup(TriviaForest forest, SyntaxNode owner)
{
    public TriviaForest Forest { get; } = forest;

    /// <summary>The syntax node the trivia belong to.</summary>
    public SyntaxNode Owner { get; } = owner;

    public List<TriviaElement> Roots { get; } = [];
}

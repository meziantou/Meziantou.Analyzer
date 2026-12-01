using System.Xml;
using System.Xml.XPath;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Meziantou.Analyzer.Internals;

/// <summary>
/// Exposes the trivia of a syntax node as an XML document, so the <c>trivia</c> function can return them. Each trivia
/// is an element named after its kind, such as <c>SingleLineCommentTrivia</c>. The child elements of a structured
/// trivia, such as a documentation comment, are the nodes of its structure.
/// </summary>
internal sealed class TriviaXPathNavigator : XPathNavigator, IBannedSyntaxNavigator
{
    private readonly TriviaGroup _group;
    private readonly XmlNameTable _nameTable;

    // null when the navigator is positioned on the document, which is the parent of the roots
    private TriviaElement? _element;
    private XPathAttribute[]? _attributes;
    private int _attributeIndex = -1;

    public TriviaXPathNavigator(TriviaGroup group)
    {
        _group = group;
        _nameTable = new NameTable();
    }

    private TriviaXPathNavigator(TriviaXPathNavigator other)
    {
        _group = other._group;
        _nameTable = other._nameTable;
        _element = other._element;
        _attributes = other._attributes;
        _attributeIndex = other._attributeIndex;
    }

    /// <summary>
    /// The trivia the navigator moves in.
    /// </summary>
    public TriviaGroup Group => _group;

    /// <summary>
    /// The element the navigator is positioned on, or the element that owns the attribute it is positioned on.
    /// </summary>
    public TriviaElement? Element => _element;

    /// <summary>
    /// The name of the attribute the navigator is positioned on, if any.
    /// </summary>
    public string? AttributeName => IsOnAttribute ? _attributes![_attributeIndex].Name : null;

    /// <summary>
    /// The span of the trivia or of the node, or the span of the attribute the navigator is positioned on.
    /// </summary>
    public ImmutableArray<TextSpan> ReportSpans
    {
        get
        {
            if (_element is null)
                return ImmutableArray<TextSpan>.Empty;

            return ImmutableArray.Create(IsOnAttribute ? _attributes![_attributeIndex].Span : TriviaForest.GetSpan(_element));
        }
    }

    /// <summary>
    /// The name of the element, followed by the name of the attribute when the navigator is positioned on one, such
    /// as <c>SingleLineCommentTrivia/@Text</c>.
    /// </summary>
    public string? ReportName
    {
        get
        {
            if (_element is null)
                return null;

            return AttributeName is { } attributeName ? GetElementName(_element) + "/@" + attributeName : GetElementName(_element);
        }
    }

    private bool IsOnAttribute => _attributeIndex >= 0;

    public override XmlNameTable NameTable => _nameTable;

    public override XPathNodeType NodeType
    {
        get
        {
            if (IsOnAttribute)
                return XPathNodeType.Attribute;

            return _element is null ? XPathNodeType.Root : XPathNodeType.Element;
        }
    }

    public override string LocalName
    {
        get
        {
            if (IsOnAttribute)
                return _attributes![_attributeIndex].LocalName;

            return _element is null ? "" : GetElementName(_element);
        }
    }

    public override string Name => IsOnAttribute ? _attributes![_attributeIndex].Name : LocalName;

    // Only the semantic attributes of the nodes of a structure are in a namespace
    public override string NamespaceURI => IsOnAttribute ? _attributes![_attributeIndex].NamespaceUri : "";

    public override string Prefix => NamespaceURI.Length > 0 ? XPathNamespaces.SemanticPrefix : "";

    public override string BaseURI => "";

    public override bool IsEmptyElement => _element is not null && !IsOnAttribute && _element.Children.Length is 0;

    public override string Value
    {
        get
        {
            if (IsOnAttribute)
                return _attributes![_attributeIndex].Value;

            return _element is null ? "" : TriviaForest.GetValue(_element);
        }
    }

    public override XPathNavigator Clone() => new TriviaXPathNavigator(this);

    /// <summary>
    /// A navigator on the same trivia, positioned on one of them.
    /// </summary>
    public TriviaXPathNavigator CreateAt(TriviaElement element)
    {
        var navigator = new TriviaXPathNavigator(this);
        navigator.SetElement(element);
        return navigator;
    }

    public override bool IsSamePosition(XPathNavigator other)
    {
        return other is TriviaXPathNavigator navigator
            && ReferenceEquals(navigator._group, _group)
            && ReferenceEquals(navigator._element, _element)
            && navigator._attributeIndex == _attributeIndex;
    }

    public override bool MoveTo(XPathNavigator other)
    {
        if (other is not TriviaXPathNavigator navigator || !ReferenceEquals(navigator._group, _group))
            return false;

        _element = navigator._element;
        _attributes = navigator._attributes;
        _attributeIndex = navigator._attributeIndex;
        return true;
    }

    public override bool MoveToFirstAttribute()
    {
        if (_element is null || IsOnAttribute)
            return false;

        _attributes ??= _group.Forest.GetAttributes(_element);
        if (_attributes.Length is 0)
            return false;

        _attributeIndex = 0;
        return true;
    }

    public override bool MoveToNextAttribute()
    {
        if (!IsOnAttribute || _attributeIndex + 1 >= _attributes!.Length)
            return false;

        _attributeIndex++;
        return true;
    }

    public override bool MoveToFirstNamespace(XPathNamespaceScope namespaceScope) => false;

    public override bool MoveToNextNamespace(XPathNamespaceScope namespaceScope) => false;

    public override bool MoveToId(string id) => false;

    public override bool MoveToFirstChild()
    {
        _group.Forest.CancellationToken.ThrowIfCancellationRequested();
        if (IsOnAttribute)
            return false;

        IReadOnlyList<TriviaElement> children = _element is null ? _group.Roots : _element.Children;
        if (children.Count is 0)
            return false;

        SetElement(children[0]);
        return true;
    }

    public override bool MoveToNext() => MoveToSibling(step: 1);

    public override bool MoveToPrevious() => MoveToSibling(step: -1);

    public override bool MoveToParent()
    {
        if (IsOnAttribute)
        {
            _attributeIndex = -1;
            return true;
        }

        if (_element is null)
            return false;

        if (_element.Parent is not { } parent)
        {
            MoveToRoot();
            return true;
        }

        SetElement(parent);
        return true;
    }

    public override void MoveToRoot()
    {
        _element = null;
        _attributes = null;
        _attributeIndex = -1;
    }

    private bool MoveToSibling(int step)
    {
        _group.Forest.CancellationToken.ThrowIfCancellationRequested();
        if (IsOnAttribute || _element is null)
            return false;

        // The trivia are the children of the document, so they are siblings of each other
        IReadOnlyList<TriviaElement> siblings = _element.Parent is { } parent ? parent.Children : _group.Roots;
        var index = _element.IndexInParent + step;
        if (index < 0 || index >= siblings.Count)
            return false;

        SetElement(siblings[index]);
        return true;
    }

    private static string GetElementName(TriviaElement element)
    {
        return SyntaxNodeXPathNavigator.GetKindName(element.IsTrivia ? element.Trivia.Kind() : element.Node!.Kind());
    }

    private void SetElement(TriviaElement element)
    {
        _element = element;
        _attributes = null;
        _attributeIndex = -1;
    }
}

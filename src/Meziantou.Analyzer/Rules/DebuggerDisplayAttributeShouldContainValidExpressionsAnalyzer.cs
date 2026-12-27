using System.Diagnostics;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Meziantou.Analyzer.Rules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DebuggerDisplayAttributeShouldContainValidExpressionsAnalyzer : DiagnosticAnalyzer
{
    private static readonly Dictionary<string, SpecialType> CSharpKeywordToTypeName = new(StringComparer.Ordinal)
    {
        ["bool"] = SpecialType.System_Boolean,
        ["byte"] = SpecialType.System_Byte,
        ["sbyte"] = SpecialType.System_SByte,
        ["char"] = SpecialType.System_Char,
        ["decimal"] = SpecialType.System_Decimal,
        ["double"] = SpecialType.System_Double,
        ["float"] = SpecialType.System_Single,
        ["int"] = SpecialType.System_Int32,
        ["uint"] = SpecialType.System_UInt32,
        ["nint"] = SpecialType.System_IntPtr,
        ["nuint"] = SpecialType.System_UIntPtr,
        ["long"] = SpecialType.System_Int64,
        ["ulong"] = SpecialType.System_UInt64,
        ["short"] = SpecialType.System_Int16,
        ["ushort"] = SpecialType.System_UInt16,
        ["object"] = SpecialType.System_Object,
        ["string"] = SpecialType.System_String,
    };

    private static readonly DiagnosticDescriptor Rule = new(
        RuleIdentifiers.DebuggerDisplayAttributeShouldContainValidExpressions,
        title: "DebuggerDisplay must contain valid members",
        messageFormat: "Member '{0}' does not exist",
        RuleCategories.Usage,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.DebuggerDisplayAttributeShouldContainValidExpressions));

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureAnalysisOfGeneratedCode(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(context =>
        {
            var attributeSymbol = context.Compilation.GetCachedTypeByMetadataName("System.Diagnostics.DebuggerDisplayAttribute");
            if (attributeSymbol is null)
                return;

            context.RegisterSymbolAction(context => AnalyzeNamedType(context, attributeSymbol), SymbolKind.NamedType);
        });
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext context, INamedTypeSymbol attributeSymbol)
    {
        var symbol = (INamedTypeSymbol)context.Symbol;
        foreach (var attribute in symbol.GetAttributes())
        {
            if (!attribute.AttributeClass.IsEqualTo(attributeSymbol))
                continue;

            {
                if (attribute.ConstructorArguments is [{ Kind: TypedConstantKind.Primitive, Value: string value }, ..])
                {
                    ValidateValue(context, symbol, attribute, value);
                }
            }

            foreach (var argument in attribute.NamedArguments)
            {
                if (argument.Key is nameof(DebuggerDisplayAttribute.Name) or nameof(DebuggerDisplayAttribute.Type) && argument.Value is { Kind: TypedConstantKind.Primitive, Value: string value2 })
                {
                    ValidateValue(context, symbol, attribute, value2);
                }
            }
        }
    }

    private static void ValidateValue(SymbolAnalysisContext context, INamedTypeSymbol symbol, AttributeData attribute, string value)
    {
        var expressions = ExtractExpressions(value.AsSpan());
        if (expressions is null)
            return;

        foreach (var expression in expressions)
        {
            if (string.IsNullOrWhiteSpace(expression))
                continue;

            var expressionSyntax = SyntaxFactory.ParseExpression(expression);
            foreach (var memberPath in ExtractMemberPaths(expressionSyntax))
            {
                if (!IsValid(context.Compilation, symbol, memberPath, out var invalidMember))
                {
                    context.ReportDiagnostic(Rule, attribute, invalidMember);
                    break;
                }
            }
        }
    }

    private static List<List<string>> ExtractMemberPaths(ExpressionSyntax expressionSyntax)
    {
        // The expression is parsed from a string and is not bound by the compiler, so it can be arbitrarily deep (a+a+...+a).
        // The sub-expressions are processed using a stack instead of recursive calls to avoid a StackOverflowException.
        // They are pushed in the reverse order, so the paths are found in the order of the expression.
        var paths = new List<List<string>>();
        var pendingExpressions = new Stack<ExpressionSyntax>();
        pendingExpressions.Push(expressionSyntax);
        while (pendingExpressions.Count > 0)
        {
            ExtractMemberPaths(paths, pendingExpressions, pendingExpressions.Pop());
        }

        return paths;

        static void ExtractMemberPaths(List<List<string>> results, Stack<ExpressionSyntax> pendingExpressions, ExpressionSyntax expressionSyntax)
        {
            var path = new List<string>();

            while (expressionSyntax is not null)
            {
                switch (expressionSyntax)
                {
                    case ParenthesizedExpressionSyntax parenthesizedExpression:
                        // Check if parentheses are necessary
                        // (Instance).Member => Instance.Member
                        // ((Instance + value)).Member => stop evaluating
                        if (path.Count is 0)
                        {
                            expressionSyntax = parenthesizedExpression.Expression;
                        }
                        else
                        {
                            if (parenthesizedExpression.Expression is MemberAccessExpressionSyntax or IdentifierNameSyntax or ParenthesizedExpressionSyntax)
                            {
                                expressionSyntax = parenthesizedExpression.Expression;
                            }
                            else
                            {
                                return;
                            }
                        }

                        break;

                    case IdentifierNameSyntax identifierName:
                        path.Insert(0, identifierName.Identifier.ValueText);
                        results.Add(path);
                        return;

                    case MemberAccessExpressionSyntax memberAccessExpression:
                        path.Insert(0, memberAccessExpression.Name.Identifier.ValueText);
                        expressionSyntax = memberAccessExpression.Expression;
                        break;

                    // The path is discarded because we don't know the return type, so the invoked expression starts a new path
                    case InvocationExpressionSyntax invocationExpression:
                        pendingExpressions.Push(invocationExpression.Expression);
                        PushArguments(pendingExpressions, invocationExpression.ArgumentList.Arguments);
                        return;

                    case BinaryExpressionSyntax binaryExpression:
                        pendingExpressions.Push(binaryExpression.Right);
                        pendingExpressions.Push(binaryExpression.Left);
                        return;

                    case PrefixUnaryExpressionSyntax unaryExpression:
                        pendingExpressions.Push(unaryExpression.Operand);
                        return;

                    case PostfixUnaryExpressionSyntax unaryExpression:
                        pendingExpressions.Push(unaryExpression.Operand);
                        return;

                    // The path is discarded because we don't know the return type, so the accessed expression starts a new path
                    case ElementAccessExpressionSyntax elementAccess:
                        pendingExpressions.Push(elementAccess.Expression);
                        PushArguments(pendingExpressions, elementAccess.ArgumentList.Arguments);
                        return;

                    default:
                        return;
                }
            }

            results.Add(path);
        }

        static void PushArguments(Stack<ExpressionSyntax> pendingExpressions, SeparatedSyntaxList<ArgumentSyntax> arguments)
        {
            for (var i = arguments.Count - 1; i >= 0; i--)
            {
                pendingExpressions.Push(arguments[i].Expression);
            }
        }
    }

    private static bool IsValid(Compilation compilation, ISymbol rootSymbol, List<string> syntax, out string? invalidMember)
    {
        if (syntax.Count is 0)
        {
            invalidMember = null;
            return true;
        }

        var firstMember = syntax[0];
        var current = FindFirstSymbol(compilation, rootSymbol, firstMember);
        if (current is null)
        {
            invalidMember = firstMember;
            return false;
        }

        foreach (var member in syntax.Skip(1))
        {
            if (current is ITypeSymbol { TypeKind: TypeKind.TypeParameter })
            {
                // Cannot continue analysis easily
                invalidMember = null;
                return true;
            }

            var next = FindSymbol(compilation, current, member);
            if (next is null)
            {
                invalidMember = member;
                return false;
            }

            current = next;
        }

        invalidMember = null;
        return true;

        static ISymbol? FindSymbol(Compilation compilation, ISymbol parent, string name)
        {
            if (parent is INamespaceOrTypeSymbol namespaceOrTypeSymbol)
            {
                // The members of the base interfaces of an interface are always enumerated, and the explicitly implemented
                // interface members are not accessible on an expression typed with the implementing type, so the members
                // of the implemented interfaces must not be enumerated
                IEnumerable<ISymbol> members = namespaceOrTypeSymbol is ITypeSymbol typeSymbol
                    ? typeSymbol.GetAllMembers(name, includeInterfaceMembers: false)
                    : namespaceOrTypeSymbol.GetMembers(name);

                if (members.FirstOrDefault() is { } member)
                {
                    if (member is INamespaceOrTypeSymbol)
                        return member;

                    // The debugger reads the value of the property
                    if (member is IPropertySymbol { GetMethod: null })
                        return null;

                    return member.GetSymbolType();
                }

                // Interfaces don't derive from System.Object, but its members are still accessible on interface-typed expressions
                if (namespaceOrTypeSymbol is ITypeSymbol { TypeKind: TypeKind.Interface })
                {
                    if (compilation.GetSpecialType(SpecialType.System_Object).GetMembers(name).FirstOrDefault() is { } objectMember)
                        return objectMember.GetSymbolType();
                }
            }

            return null;
        }

        static ISymbol? FindFirstSymbol(Compilation compilation, ISymbol rootSymbol, string name)
        {
            // The name is looked up in the type, then in its containing types and its containing namespaces
            for (var symbol = rootSymbol; symbol is not null and not INamespaceSymbol { IsGlobalNamespace: true }; symbol = symbol.ContainingSymbol)
            {
                // The namespace of a type declared in the compilation only contains the types of the compilation
                var scope = symbol is INamespaceSymbol namespaceSymbol ? compilation.GetCompilationNamespace(namespaceSymbol) ?? symbol : symbol;
                if (FindSymbol(compilation, scope, name) is { } result)
                    return result;
            }

            return FindGlobalSymbol(compilation, name);
        }

        static ISymbol? FindGlobalSymbol(Compilation compilation, string name)
        {
            if (CSharpKeywordToTypeName.TryGetValue(name, out var specialType))
                return compilation.GetSpecialType(specialType);

            return compilation.GlobalNamespace.GetMembers(name).FirstOrDefault();
        }
    }

    private static List<string>? ExtractExpressions(ReadOnlySpan<char> value)
    {
        List<string>? result = null;

        while (!value.IsEmpty)
        {
            var startIndex = IndexOf(value, '{');
            if (startIndex < 0)
                break;

            value = value[(startIndex + 1)..];
            var endIndex = IndexOf(value, '}');
            if (endIndex < 0)
                break;

            var expression = value[..endIndex];
            result ??= [];
            result.Add(expression.ToString());

            value = value[(endIndex + 1)..];
        }

        return result;

        static int IndexOf(ReadOnlySpan<char> value, char c)
        {
            var skipped = 0;
            while (!value.IsEmpty)
            {
                var index = value.IndexOfAny(c, '\\');
                if (index < 0)
                    return -1;

                if (value[index] == c)
                    return index + skipped;

                if (index + 1 < value.Length)
                {
                    skipped += index + 2;
                    value = value[(index + 2)..];
                }
                else
                {
                    return -1;
                }
            }

            return -1;
        }
    }
}

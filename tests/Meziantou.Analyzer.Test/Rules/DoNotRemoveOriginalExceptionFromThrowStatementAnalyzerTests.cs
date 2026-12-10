using CodeFixTest = Meziantou.Analyzer.Test.Harness.CSharpCodeFixTest<
    Meziantou.Analyzer.Rules.DoNotRemoveOriginalExceptionFromThrowStatementAnalyzer,
    Meziantou.Analyzer.Rules.DoNotRemoveOriginalExceptionFromThrowStatementFixer>;

namespace Meziantou.Analyzer.Test.Rules;

public sealed class DoNotRemoveOriginalExceptionFromThrowStatementAnalyzerTests
{
    private static CodeFixTest CreateTest() => new();

    [Fact]
    public Task NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample()
                {
                    throw new System.Exception();

                    try
                    {
                        throw new System.Exception();
                    }
                    catch (System.Exception ex)
                    {
                        throw new System.Exception("test", ex);
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task ShouldReportDiagnostic_DerivedException()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample()
                {
                    try
                    {
                    }
                    catch (System.InvalidOperationException ex)
                    {
                        {|MA0027:throw ex;|}
                    }
                }
            }
            """;
        test.FixedCode = """
            class Test
            {
                internal void Sample()
                {
                    try
                    {
                    }
                    catch (System.InvalidOperationException ex)
                    {
                        throw;
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task ShouldReportDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample()
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        _ = ex;
                        {|MA0027:throw ex;|}
                    }
                }
            }
            """;
        test.FixedCode = """
            class Test
            {
                internal void Sample()
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        _ = ex;
                        throw;
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_Lambda()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        System.Action a = () => { throw ex; };
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_ExpressionBodiedLambda()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        System.Action a = () => throw ex;
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_AnonymousMethod()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        System.Action a = delegate { throw ex; };
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_LocalFunction()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        void Local()
                        {
                            throw ex;
                        }

                        Local();
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_FinallyInCatch()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        try
                        {
                        }
                        finally
                        {
                            throw ex;
                        }
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_ThrowExpression()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        _ = value ?? throw ex;
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_LocalReassigned()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        ex = new System.InvalidOperationException();
                        throw ex;
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_LocalReassignedAfterThrow()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        if (value is null)
                            throw ex;

                        ex = new System.InvalidOperationException();
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_LocalPassedByRef()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        Update(ref ex);
                        throw ex;

                        static void Update(ref System.Exception e) => e = new System.InvalidOperationException();
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_LocalPassedAsOut()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        Create(out ex);
                        throw ex;

                        static void Create(out System.Exception e) => e = new System.InvalidOperationException();
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_LocalDeconstructed()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        (ex, _) = (new System.InvalidOperationException(), 0);
                        throw ex;
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NoDiagnostic_LocalReassignedInLambda()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample(object value)
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        System.Action a = () => ex = new System.InvalidOperationException();
                        a();
                        throw ex;
                    }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task ShouldReportDiagnostic_InTryBlockInsideCatch()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                internal void Sample()
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        try
                        {
                            {|MA0027:throw ex;|}
                        }
                        finally
                        {
                        }
                    }
                }
            }
            """;
        test.FixedCode = """
            class Test
            {
                internal void Sample()
                {
                    try
                    {
                    }
                    catch (System.Exception ex)
                    {
                        try
                        {
                            throw;
                        }
                        finally
                        {
                        }
                    }
                }
            }
            """;

        return test.RunAsync();
    }
}

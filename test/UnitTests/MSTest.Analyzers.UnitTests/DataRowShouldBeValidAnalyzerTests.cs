// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.DataRowShouldBeValidAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class DataRowShouldBeValidAnalyzerTests
{
    [TestMethod]
    public async Task GenericArrayArguments_WideningReferenceTypes_AreIndependentOfArgumentOrder()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                [TestMethod]
                [DataRow(new string[] { "first" }, new object[] { "second" })]
                [DataRow(new object[] { "first" }, new string[] { "second" })]
                public void Check<T>(T first, T second) { }
            }
            """;
        await VerifyCS.VerifyAnalyzerAsync(source);
    }

    [TestMethod]
    [DataRow("bool", "true", DisplayName = "BooleanArray")]
    [DataRow("byte", "17", DisplayName = "ByteArray")]
    [DataRow("char", "'q'", DisplayName = "CharacterArray")]
    [DataRow("double", "1.25", DisplayName = "DoubleArray")]
    [DataRow("short", "17", DisplayName = "Int16Array")]
    [DataRow("long", "17", DisplayName = "Int64Array")]
    [DataRow("sbyte", "-17", DisplayName = "SByteArray")]
    [DataRow("float", "1.25f", DisplayName = "SingleArray")]
    [DataRow("string", "\"text\"", DisplayName = "StringArray")]
    [DataRow("ushort", "17", DisplayName = "UInt16Array")]
    [DataRow("uint", "17", DisplayName = "UInt32Array")]
    [DataRow("ulong", "17", DisplayName = "UInt64Array")]
    [DataRow("object", "17", DisplayName = "ObjectArray")]
    [DataRow("System.Type", "typeof(int)", DisplayName = "TypeArray")]
    [DataRow("SmallEnum", "SmallEnum.Value", DisplayName = "EnumWithByteUnderlyingType")]
    public async Task GenericArrayArguments_AllLegalElementTypes_AreInferredWithoutDiagnostic(string elementType, string element)
    {
        string source = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public enum SmallEnum : byte { Value = 17 }
            [TestClass]
            public class Tests
            {
                [TestMethod]
                [DataRow(new object[] { new {{elementType}}[] { {{element}} } })]
                public void Check<T>(T[] values) { }
            }
            """;
        await VerifyCS.VerifyAnalyzerAsync(source);
    }

    [TestMethod]
    public async Task WhenTrailingCancellationTokenIsOmitted_NoDiagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using Token = System.Threading.CancellationToken;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [DataRow()]
                public void TokenOnly(CancellationToken token) { }

                [TestMethod]
                [DataRow(7)]
                public void DataAndToken(int value, Token token) { }

                [TestMethod]
                [DataRow(7)]
                public void OptionalToken(int value, CancellationToken token = default) { }

                [TestMethod]
                [DataRow()]
                [DataRow(11)]
                [DataRow(13, "provided")]
                public void OptionalData(int value = 3, string label = "fallback", CancellationToken token = default) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenOmittedCancellationTokenFollowsGenericData_NoDiagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [DataRow(7)]
                [DataRow("text")]
                [DataRow(11, null)]
                public void Generic<T>(T value, CancellationToken token) { }

                [TestMethod]
                [DataRow(7)]
                [DataRow(11, null)]
                public void OptionalGeneric<T>(T value = default, CancellationToken token = default) { }

                [TestMethod]
                [DataRow(new int[] { 3, 5 })]
                public void GenericArray<T>(T[] values, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenCancellationTokenIsExplicitlyNull_NoDiagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [DataRow(null)]
                public void TokenOnly(CancellationToken token) { }

                [TestMethod]
                [DataRow(7, null)]
                public void DataAndToken(int value, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTrailingCancellationTokenFollowsSingleObjectArray_NoDiagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [DataRow(7)]
                [DataRow(7, "array")]
                [DataRow(11, "array", true)]
                public void ArrayData(object[] values, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenOmittedCancellationTokenFollowsTypedArray_RequiresArrayArgument()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:DataRow(1, 2)|}]
                [{|#1:DataRow()|}]
                [{|#2:DataRow(7)|}]
                [DataRow(new int[] { 1, 2 })]
                [DataRow(new int[] { })]
                [DataRow(new int[] { 1, 2 }, null)]
                public void TypedArray(int[] values, CancellationToken token) { }

                [TestMethod]
                [DataRow(1, 2)]
                [DataRow(new int[] { 1, 2 })]
                public void LegacyArray(int[] values) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(0).WithArguments(2, 1),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(1).WithArguments(0, 1),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentTypeMismatchRule).WithLocation(2)
                .WithArguments("Parameter 'values' expects type 'int[]', but the provided value has type 'int'"));
    }

    [TestMethod]
    public async Task WhenGenericDataBeforeCancellationTokenIsWholeArray_NoDiagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [DataRow(new int[] { 3, 5 })]
                [DataRow((object)new string[] { "a", "b" })]
                [DataRow(new object[] { new object[] { 1, "a" } })]
                [DataRow(new int[] { }, null)]
                public void WholeArray<T>(T value, CancellationToken token) { }

                [TestMethod]
                [DataRow(7, new int[] { 3, 5 })]
                public void ArrayElement<T>(T value, T[] values, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenGenericDataBeforeCancellationTokenIsTypeArray_NoDiagnostic()
    {
        string code = """
            using System;
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [DataRow((object)new Type[] { typeof(int) })]
                [DataRow((object)new Type[] { })]
                [DataRow(new Type[] { typeof(string) }, null)]
                public void WholeArray<T>(T value, CancellationToken token) { }

                [TestMethod]
                [DataRow((object)new Type[] { typeof(int) })]
                public void ArrayElement<T>(T[] values, CancellationToken token) { }

                [TestMethod]
                [DataRow(typeof(int), new Type[] { typeof(string) })]
                public void ScalarFirst<T>(T value, T[] values, CancellationToken token) { }

                [TestMethod]
                [DataRow(new Type[] { typeof(string) }, typeof(int))]
                public void ArrayFirst<T>(T[] values, T value, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenGenericArrayDataHasConflictingTypes_Diagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:DataRow(new int[] { 3, 5 }, 7)|}]
                [{|#1:DataRow(7, new int[] { 3, 5 })|}]
                public void DifferentTypes<T>(T first, T second, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentConflictingTypesRule).WithLocation(0).WithArguments("T", "int[]", "Int32"),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentConflictingTypesRule).WithLocation(1).WithArguments("T", "Int32", "int[]"));
    }

    [TestMethod]
    public async Task WhenTrailingCancellationTokenHasMissingOrExtraRealData_Diagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:DataRow()|}]
                public void MissingAll(int value, CancellationToken token) { }

                [TestMethod]
                [{|#1:DataRow(7)|}]
                public void MissingSecond(int first, string second, CancellationToken token) { }

                [TestMethod]
                [{|#2:DataRow(7, null, "extra")|}]
                public void ExtraData(int value, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(0).WithArguments(0, 1),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(1).WithArguments(1, 2),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(2).WithArguments(3, 1));
    }

    [TestMethod]
    public async Task WhenTrailingCancellationTokenHasWrongRealData_Diagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:DataRow("wrong", 7)|}]
                public void WrongData(int value, string label, CancellationToken token) { }

                [TestMethod]
                [{|#1:DataRow(7, 11)|}]
                public void WrongExplicitToken(int value, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentTypeMismatchRule).WithLocation(0)
                .WithArguments("Parameter 'value' expects type 'int', but the provided value has type 'string'; Parameter 'label' expects type 'string', but the provided value has type 'int'"),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(1).WithArguments(2, 1));
    }

    [TestMethod]
    public async Task WhenCancellationTokenIsNotTrailingByValue_Diagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:DataRow()|}]
                public void Nullable(CancellationToken? token) { }

                [TestMethod]
                [{|#1:DataRow()|}]
                public void Source(CancellationTokenSource source) { }

                [TestMethod]
                [{|#2:DataRow()|}]
                public void ByRef(ref CancellationToken token) { }

                [TestMethod]
                [{|#3:DataRow(7)|}]
                public void NonTrailing(CancellationToken token, int value) { }

                [TestMethod]
                [{|#4:DataRow()|}]
                public void SameName(Other.CancellationToken token) { }
            }

            namespace Other
            {
                public struct CancellationToken { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(0).WithArguments(0, 1),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(1).WithArguments(0, 1),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(2).WithArguments(0, 1),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(3).WithArguments(1, 2),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(4).WithArguments(0, 1));
    }

    [TestMethod]
    public async Task WhenGenericDataBeforeCancellationTokenCannotBeInferred_Diagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:DataRow(null)|}]
                public void Generic<T>(T value, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(0).WithArguments("T"));
    }

    [TestMethod]
    public async Task WhenEmptyDataRowWithOptionalGenericDataBeforeCancellationToken_Diagnostic()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:DataRow()|}]
                [{|#1:DataRow(new object[] { })|}]
                public void Generic<T>(T value = default, CancellationToken token = default) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(0).WithArguments("T"),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(1).WithArguments("T"));
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithOneArgument_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1)]
                [TestMethod]
                public void TestMethod1(int a)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithOneArgumentAndWithDataTestMethodAttribute_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1)]
                [DataTestMethod]
                public void TestMethod1(int a)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code, useMSTestV4: true);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithOneArgumentAndWithDerivedTestMethodAttribute_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class DerivedTestMethod : TestMethodAttribute
            {
            }

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1)]
                [DerivedTestMethod]
                public void TestMethod1(int a)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithThreeArguments_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1, 2, 3)]
                [TestMethod]
                public void TestMethod1(int a, int b, int c)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithThreeArgumentsAndMethodHasParamsArgument_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1, 2, 3)]
                [TestMethod]
                public void TestMethod1(params object[] o)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithThreeArgumentsAndMethodHasArrayArgument_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1, 2, 3)]
                [TestMethod]
                public void TestMethod1(object[] o)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowPassesOneItemAndParameterExpectsArray_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [{|#0:DataRow(1)|}]
                [TestMethod]
                public void TestMethod1(object[] o)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentTypeMismatchRule)
                .WithLocation(0)
                .WithArguments("Parameter 'o' expects type 'object[]', but the provided value has type 'int'"));
    }

    [TestMethod]
    public async Task WhenDataRowHasThreeArgumentsAndMethodHasAnIntegerAndAnArrayArgument_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [{|#0:DataRow(1, 2, 3)|}]
                [TestMethod]
                public void TestMethod1(int i, object[] o)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule)
                .WithLocation(0)
                .WithArguments(3, 2));
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithOneArgumentAndMethodHasAPrimitiveTypeAndAParamsArgument_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1)]
                [TestMethod]
                public void TestMethod1(int a, params object[] o)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithThreeArgumentsAndMethodHasAPrimitiveTypeAndAParamsArgument_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1, 2, 3)]
                [TestMethod]
                public void TestMethod1(int a, params object[] o)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithOneArgumentAndMethodHasAPrimitiveTypeAndAParamsStringArgument_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1)]
                [TestMethod]
                public void TestMethod1(int a, params string[] o)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithOneArgumentAndMethodHasAPrimitiveTypeAndADefaultArgument_NoDiagnostic()
    {
        string code = """
            #nullable enable

            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1)]
                [TestMethod]
                public void TestMethod1(int a, object?[]? o = null)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithOneArgumentAndIntegersAreAssignableToDoubles_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1)]
                [TestMethod]
                public void TestMethod1(double d)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithOneArgumentAndCharsAreAssignableToIntegers_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow('c')]
                [TestMethod]
                public void TestMethod1(int i)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowIsCorrectlyDefinedWithOneArgumentAndNullsAreAssignableToIntegers_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(null)]
                [TestMethod]
                public void TestMethod1(int i)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDataRowHasOneNullArgumentAndMethodHasNoArguments_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [{|#0:DataRow(null)|}]
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule)
                .WithLocation(0)
                .WithArguments(1, 0));
    }

    [TestMethod]
    public async Task WhenDataRowIsNotSetOnATestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1)]
                public void {|#0:TestMethod1|}(int i)
                {
                }
            }
            """
        ;

        await VerifyCS.VerifyAnalyzerAsync(code, VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.DataRowOnTestMethodRule).WithLocation(0));
    }

    [TestMethod]
    public async Task WhenDataRowHasNoArgsButMethodHasOneArgument_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [{|#0:DataRow()|}]
                [TestMethod]
                public void TestMethod1(int i)
                {
                }
            }
            """
        ;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule)
                .WithLocation(0)
                .WithArguments(0, 1));
    }

    [TestMethod]
    public async Task WhenDataRowHasArgumentMismatchWithTestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [{|#0:DataRow(1, 2, 3)|}]
                [TestMethod]
                public void TestMethod1(int i, int j, int k, int l)
                {
                }
            }
            """
        ;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule)
                .WithLocation(0)
                .WithArguments(3, 4));
    }

    [TestMethod]
    public async Task WhenDataRowHasArgumentMismatchWithTestMethod2_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [{|#0:DataRow(1, 2, 3)|}]
                [TestMethod]
                public void TestMethod1(int i, int j)
                {
                }
            }
            """
        ;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule)
                .WithLocation(0)
                .WithArguments(3, 2));
    }

    [TestMethod]
    public async Task WhenDataRowHasArgumentMismatchWithTestMethod3_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [{|#0:DataRow(1, 2, 3)|}]
                [TestMethod]
                public void TestMethod1(int i, object o)
                {
                }
            }
            """
        ;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule)
                .WithLocation(0)
                .WithArguments(3, 2));
    }

    [TestMethod]
    public async Task WhenDataRowHasTypeMismatchWithTestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [{|#0:DataRow(1, 2, 3)|}]
                [TestMethod]
                public void TestMethod1(int i, int j, string s)
                {
                }
            }
            """
        ;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentTypeMismatchRule)
                .WithLocation(0)
                .WithArguments("Parameter 's' expects type 'string', but the provided value has type 'int'"));
    }

    [TestMethod]
    public async Task WhenDataRowHasDecimalDoubleTypeMismatch_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [{|#0:DataRow("Luxury Car", "Alice Johnson", 1500.00, "https://example.com/luxurycar.jpg", "https://example.com/luxurycar")|}]
                [TestMethod]
                public void TestMethod1(string name, string reservedBy, decimal price, string imageUrl, string link)
                {
                }
            }
            """
        ;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentTypeMismatchRule)
                .WithLocation(0)
                .WithArguments("Parameter 'price' expects type 'decimal', but the provided value has type 'double'"));
    }

    [TestMethod]
    public async Task WhenDataRowHasMultipleTypeMismatches_SingleDiagnosticWithAllMismatches()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [{|#0:DataRow(1, 2, 3)|}]
                [TestMethod]
                public void TestMethod1(string s, decimal d, bool b)
                {
                }
            }
            """
        ;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentTypeMismatchRule)
                .WithLocation(0)
                .WithArguments("Parameter 's' expects type 'string', but the provided value has type 'int'; Parameter 'b' expects type 'bool', but the provided value has type 'int'"));
    }

    [TestMethod]
    public async Task DefaultArguments()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataRow(1L, "s")]                      // Correct count (using optional default value)
                [DataRow(1L, "s", true)]                // Correct count
                [{|#0:DataRow(1L, "s", true, "a")|}]    // Too many args
                [{|#1:DataRow(1L)|}]                    // Not enough args
                [TestMethod]
                public void TestMethod1(long l, string s, bool b = false)
                {
                }

                [DataRow(1L, "s")]                          // Correct count (using optional default value)
                [DataRow(1L, "s", true)]                    // Correct count (using some default)
                [DataRow(1L, "s", true, 1.0)]               // Correct count
                [DataRow(1L, "s", true, 1.0, "a", false)]   // Extra args are swallowed by params
                [{|#2:DataRow(1L)|}]                        // Not enough args
                [TestMethod]
                public void TestMethod2(long l, string s, bool b = false, double d = 1.0, params object[] others)
                {
                }
            }
            """
        ;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(0).WithArguments(4, 3),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(1).WithArguments(1, 3),
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.ArgumentCountMismatchRule).WithLocation(2).WithArguments(1, 5));
    }

    [TestMethod]
    public async Task Testfx_2606_NullArgumentForArray()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            
            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [DataRow(
                    "123",
                    new string[] { "something" },
                    null)]
                [DataRow(
                    "123",
                    null,
                    new string[] { "something" })]
                public void TestSomething(
                    string x,
                    string[] y,
                    string[] z)
                {
                    Assert.AreEqual("123", x);
                    Assert.IsNotNull(y);
                    Assert.IsNull(z);
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task Issue2856_ArraysInDataRow_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [DataRow(new int[] { })]
                [DataRow(new int[] { 11 })]
                [DataRow(new int[] { 11, 1337, 12 })]
                public void ItemsTest(int[] input)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenMethodIsGeneric()
    {
        string code = """
            using System;
            using System.Collections.Generic;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestClass
            {
                [TestMethod]
                [DataRow(0)] // This is an unfortunate false negative that will blow up at runtime.
                public void AMethodWithBadConstraints<T>(T p) where T : IDisposable
                    => Assert.Fail($"Test method 'AMethodWithBadConstraints' did run with T type being '{typeof(T)}'.");

                [TestMethod]
                [DataRow((byte)1)]
                [DataRow((int)2)]
                [DataRow("Hello world")]
                [{|#0:DataRow(null)|}]
                public void ParameterizedMethodSimple<T>(T parameter)
                    => Assert.Fail($"Test method 'ParameterizedMethodSimple' did run with parameter '{parameter?.ToString() ?? "<null>"}' and type '{typeof(T)}'.");

                [TestMethod]
                [{|#1:DataRow((byte)1, "Hello world", (int)2, 3)|}]
                [DataRow(null, "Hello world", "Hello again", 3)]
                [{|#2:DataRow("Hello hello", "Hello world", null, null)|}]
                [{|#3:{|#4:DataRow(null, null, null, null)|}|}]
                public void ParameterizedMethodTwoGenericParametersAndFourMethodParameters<T1, T2>(T2 p1, string p2, T2 p3, T1 p4)
                    => Assert.Fail($"Test method 'ParameterizedMethodTwoGenericParametersAndFourMethodParameters' did run with parameters '{p1?.ToString() ?? "<null>"}', '{p2 ?? "<null>"}', '{p3?.ToString() ?? "<null>"}', '{p4?.ToString() ?? "<null>"}' and generic types '{typeof(T1)}', '{typeof(T2)}'.");

                [TestMethod]
                [{|#5:DataRow((byte)1)|}]
                [{|#6:DataRow((byte)1, 2)|}]
                [{|#7:DataRow("Hello world")|}]
                [{|#8:DataRow(null)|}]
                [{|#9:DataRow(null, "Hello world")|}]
                public void ParameterizedMethodSimpleParams<T>(params T[] parameter)
                    => Assert.Fail($"Test method 'ParameterizedMethodSimple' did run with parameter '{string.Join(",", parameter)}' and type '{typeof(T)}'.");
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            // /0/Test0.cs(17,6): warning MSTEST0014: The type of the generic parameter 'T' could not be inferred.
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(0).WithArguments("T"),
            // /0/Test0.cs(22,6): warning MSTEST0014: Found two conflicting types for generic parameter 'T2'. The conflicting types are 'Byte' and 'Int32'.
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentConflictingTypesRule).WithLocation(1).WithArguments("T2", "Byte", "Int32"),
            // /0/Test0.cs(24,6): warning MSTEST0014: The type of the generic parameter 'T1' could not be inferred.
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(2).WithArguments("T1"),
            // /0/Test0.cs(25,6): warning MSTEST0014: The type of the generic parameter 'T1' could not be inferred.
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(3).WithArguments("T1"),
            // /0/Test0.cs(25,6): warning MSTEST0014: The type of the generic parameter 'T2' could not be inferred.
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(4).WithArguments("T2"),
            // /0/Test0.cs(30,6): warning MSTEST0014: The type of the generic parameter 'T' could not be inferred.
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(5).WithArguments("T"),
            // /0/Test0.cs(31,6): warning MSTEST0014: The type of the generic parameter 'T' could not be inferred.
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(6).WithArguments("T"),
            // /0/Test0.cs(32,6): warning MSTEST0014: The type of the generic parameter 'T' could not be inferred.
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(7).WithArguments("T"),
            // /0/Test0.cs(33,6): warning MSTEST0014: The type of the generic parameter 'T' could not be inferred.
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(8).WithArguments("T"),
            // /0/Test0.cs(34,6): warning MSTEST0014: The type of the generic parameter 'T' could not be inferred.
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentNotResolvedRule).WithLocation(9).WithArguments("T"));
    }

    [TestMethod]
    public async Task WhenMethodIsGenericWithEnumArgument()
    {
        string code = """
            using System;
            using System.Collections.Generic;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestClass
            {
                [TestMethod]
                [DataRow(ConsoleColor.Red)]
                public void TestMethod<T>(T t)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenMethodIsNestedGeneric()
    {
        string code = """
            using System;
            using System.Collections.Generic;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestClass
            {
                [TestMethod]
                [DataRow(new int[] { 0, 1 })]
                public void TestMethodWithGenericIntArray<T>(T[] p)
                {
                }

                [TestMethod]
                [DataRow(new int[] { })]
                public void TestMethodWithGenericIntArrayEmpty<T>(T[] p)
                {
                }

                [TestMethod]
                [DataRow(new ConsoleColor[] { ConsoleColor.Green, ConsoleColor.Red })]
                public void TestMethodWithGenericEnumArray<T>(T[] p)
                {
                }

                [TestMethod]
                [DataRow(new ConsoleColor[] { })]
                public void TestMethodWithGenericEnumArrayEmpty<T>(T[] p)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenNonTestMethodHasNoDataRow_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestClass
            {
                public void Helper(int i)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenNonTestMethodHasInvalidDataRow_OnlyReportsMissingTestMethod()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestClass
            {
                [DataRow(1, 2)]
                public void {|#0:Helper|}(int i)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.DataRowOnTestMethodRule).WithLocation(0));
    }

    [TestMethod]
    public async Task WhenGenericMethodHasNonGenericParametersWithDifferentArgumentTypes_NoConflict()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestClass
            {
                [TestMethod]
                [DataRow(1, 1, "a")]
                public void TestMethod<T>(T t, object a, object b)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenGenericParameterReceivesArrayAndScalar_ReportsArrayConflict()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestClass
            {
                [TestMethod]
                [{|#0:DataRow(new object[] { 1 }, "a")|}]
                public void TestMethod<T>(T a, T b)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentConflictingTypesRule).WithLocation(0).WithArguments("T", "object[]", "String"));
    }

    [TestMethod]
    public async Task WhenGenericArrayParametersReceiveConflictingElementTypes_ReportsElementTypes()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestClass
            {
                [TestMethod]
                [{|#0:DataRow(new int[] { 1 }, new string[] { "a" })|}]
                public void TestMethod<T>(T[] a, T[] b)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.Diagnostic(DataRowShouldBeValidAnalyzer.GenericTypeArgumentConflictingTypesRule).WithLocation(0).WithArguments("T", "Int32", "String"));
    }

    [TestMethod]
    public async Task WhenGenericArgumentWidensInferredType_LaterArgumentsUseWidenedType()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestClass
            {
                [TestMethod]
                [DataRow(new string[] { "a" }, new object[] { 1 }, new int[] { 1 })]
                public void TestMethod<T>(T[] a, T[] b, T[] c)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }
}

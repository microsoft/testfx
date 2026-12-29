// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Globalization;
using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.CombinatorialDataRecommendationsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyValidity = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.CombinatorialDataShouldBeValidAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class CombinatorialDataRecommendationsAnalyzerTests
{
    [TestMethod]
    public async Task ExhaustiveRowsWithTrailingCancellationToken_RecommendCombinatorialData()
    {
        const string source = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial;

            public enum Color { Red = -1, Blue = 7 }

            [TestClass]
            public class Tests
            {
                [TestMethod]
                [DataRow(true, Color.Blue)]
                [DataRow(true, Color.Red)]
                [DataRow(false, Color.Blue)]
                [DataRow(false, Color.Red)]
                public void {|#0:Check|}(bool enabled, Color color, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(source, Diagnostic("MSTEST0095", "Use CombinatorialData instead of exhaustive DataRow attributes"));
    }

    [TestMethod]
    public async Task SingleColumnNullableRows_RecommendCombinatorialData()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial;

            [TestClass]
            public class Tests
            {
                [TestMethod, DataRow(null), DataRow(true), DataRow(false)]
                public void {|#0:Check|}(bool? enabled) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(source, Diagnostic("MSTEST0095", "Use CombinatorialData instead of exhaustive DataRow attributes"));
    }

    [TestMethod]
    [DataRow("bool", typeof(bool))]
    [DataRow("bool?", typeof(bool?))]
    [DataRow("int", typeof(int))]
    [DataRow("int?", typeof(int?))]
    [DataRow("Color", typeof(Color))]
    [DataRow("Color?", typeof(Color?))]
    public async Task RuntimeInferredRows_MatchAnalyzerDomains(string type, Type runtimeType)
    {
        MethodInfo method = typeof(CombinatorialDataRecommendationsAnalyzerTests)
            .GetMethod(nameof(RuntimeDataMethod), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(runtimeType);
        string rows = string.Join(Environment.NewLine, new CombinatorialDataAttribute().GetData(method)
            .Select(static row => row switch
            {
                [null] => "[DataRow(null)]",
                [bool value] => value ? "[DataRow(true)]" : "[DataRow(false)]",
                [int value] => $"[DataRow({value.ToString(CultureInfo.InvariantCulture)})]",
                [Color value] => $"[DataRow(Color.{value})]",
                _ => throw new InvalidOperationException("Expected exactly one inferred value per row."),
            }));

        string source = $$"""
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public enum Color : sbyte { Red = -1, Blue = 7 }

            [TestClass]
            public class Tests
            {
                [TestMethod]
                {{rows}}
                public void {|#0:Check|}({{type}} value, CancellationToken token) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(source, Diagnostic("MSTEST0095", "Use CombinatorialData instead of exhaustive DataRow attributes"));
        await VerifyValidity.VerifyAnalyzerAsync(ValuesSource(type, string.Empty));
    }

    [TestMethod]
    public async Task ReorderedCartesianProduct_IsNotRecommended()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial;

            [TestClass]
            public class Tests
            {
                [TestMethod, DataRow(false, 0), DataRow(false, 1), DataRow(true, 0), DataRow(true, 1)]
                public void Check(bool enabled, int number) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(source);
    }

    [TestMethod]
    [DataRow("", DisplayName = "Partial product")]
    [DataRow("[DataRow(false, 0)]", DisplayName = "Duplicate instead of missing tuple")]
    [DataRow("[DataRow(false, 1, DisplayName = \"Disabled\")]", DisplayName = "Customized row")]
    [DataRow("[DataRow(false, 2)]", DisplayName = "Value outside inferred domain")]
    [DataRow("[DataRow(false, (short)1)]", DisplayName = "Mismatched constant type")]
    [DataRow("[DataRow(false, 1), CombinatorialData]", DisplayName = "Competing data source")]
    public async Task NonEquivalentRows_AreNotRecommended(string finalRow)
    {
        string source = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial;

            [TestClass]
            public class Tests
            {
                [TestMethod]
                [DataRow(true, 0)]
                [DataRow(true, 1)]
                [DataRow(false, 0)]
                {{finalRow}}
                public void Check(bool enabled, int number) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(source);
    }

    [TestMethod]
    [DataRow("bool", "true, false", DisplayName = "Boolean constants")]
    [DataRow("int?", "null, 0, 1", DisplayName = "Nullable integer defaults")]
    [DataRow("Color", "Color.Blue, Color.Red", DisplayName = "Sparse enum")]
    public async Task ExplicitInferredDomain_RecommendRemovingValues(string type, string values)
    {
        string source = ValuesSource(type, $"[{{|#0:CombinatorialValues({values})|}}]");
        await VerifyCS.VerifyAnalyzerAsync(source, Diagnostic("MSTEST0096", "Remove redundant CombinatorialValues attribute"));
    }

    [TestMethod]
    [DataRow("bool", "[CombinatorialValues(true)]", DisplayName = "Subset")]
    [DataRow("bool", "[CombinatorialValues(true, true)]", DisplayName = "Duplicate")]
    [DataRow("bool", "[CombinatorialValues(false, true)]", DisplayName = "Reordered boolean values")]
    [DataRow("int", "[CombinatorialValues(0, 1, 2)]", DisplayName = "Superset")]
    [DataRow("int", "[CombinatorialValues(0u, 1u)]", DisplayName = "Mismatched constant type")]
    [DataRow("Aliased", "[CombinatorialValues(Aliased.First, Aliased.Second)]", DisplayName = "Enum aliases")]
    [DataRow("int", "[CombinatorialValues(0, 1), CombinatorialRange(0, 2)]", DisplayName = "Competing provider")]
    public async Task NonEquivalentExplicitValues_AreNotRecommended(string type, string attributes)
        => await VerifyCS.VerifyAnalyzerAsync(ValuesSource(type, attributes));

    private static DiagnosticResult Diagnostic(string id, string message)
        => new DiagnosticResult(id, DiagnosticSeverity.Info).WithLocation(0).WithMessage(message);

    private static void RuntimeDataMethod<T>(T value, CancellationToken token)
    {
    }

    private static string ValuesSource(string type, string attributes) =>
        $$"""
        using Microsoft.VisualStudio.TestTools.UnitTesting;
        using Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial;

        public enum Color { Red = -1, Blue = 7 }
        public enum Aliased { First, Second = First }

        [TestClass]
        public class Tests
        {
            [TestMethod, CombinatorialData]
            public void Check({{attributes}} {{type}} value) { }
        }
        """;

    private enum Color : sbyte
    {
        Red = -1,
        Blue = 7,
    }
}

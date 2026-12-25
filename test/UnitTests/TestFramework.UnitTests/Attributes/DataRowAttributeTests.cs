// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting.Internal;
using Microsoft.VisualStudio.TestTools.UnitTesting.Resources;

using Moq;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests.Attributes;

public class DataRowAttributeTests : TestContainer
{
    public void DefaultConstructorSetsEmptyArrayPassed()
    {
        var dataRow = new DataRowAttribute();

        dataRow.Data.Should().BeEquivalentTo(Array.Empty<object>());
    }

    public void ConstructorShouldSetDataPassed()
    {
        var dataRow = new DataRowAttribute("mercury");

        dataRow.Data.Should().BeEquivalentTo(new object[] { "mercury" });
    }

    public void ConstructorShouldSetNullDataPassed()
    {
        var dataRow = new DataRowAttribute(null);

        dataRow.Data.Should().BeEquivalentTo(new object?[] { null });
    }

    public void ObjectConstructorWrapsSingleValueIncludingNull()
    {
        new DataRowAttribute((object?)null).Data.Should().Equal([null]);
        new DataRowAttribute((object?)"mercury").Data.Should().Equal(["mercury"]);
    }

    public void ParamsConstructorTreatsNullArrayAsOneNullValue()
        => new DataRowAttribute((object?[]?)null).Data.Should().Equal([null]);

    public void ConstructorShouldSetMultipleDataValuesPassed()
    {
        var dataRow = new DataRowAttribute("mercury", "venus", "earth");

        dataRow.Data.Should().BeEquivalentTo(new object[] { "mercury", "venus", "earth" });
    }

    public void ConstructorShouldSetANullDataValuePassedInParams()
    {
        var dataRow = new DataRowAttribute("neptune", null);

        dataRow.Data.Should().BeEquivalentTo(new object?[] { "neptune", null });
    }

    public void ConstructorShouldSetANullDataValuePassedInAsADataArg()
    {
        var dataRow = new DataRowAttribute(null, "logos");

        dataRow.Data.Should().BeEquivalentTo(new object?[] { null, "logos" });
    }

    public void ConstructorShouldSetMultipleDataArrays()
    {
        // Fixes https://github.com/microsoft/testfx/issues/1180
        var dataRow = new DataRowAttribute(new[] { "a" }, new[] { "b" });

        dataRow.Data.Should().HaveCount(2);
        dataRow.Data[0].Should().BeOfType<string[]>().Which.Should().BeEquivalentTo(["a"]);
        dataRow.Data[1].Should().BeOfType<string[]>().Which.Should().BeEquivalentTo(["b"]);
    }

    public void GetDataShouldReturnDataPassed()
    {
        var dataRow = new DataRowAttribute("mercury");

        dataRow.GetData(null!).Single().Should().BeEquivalentTo(new object[] { "mercury" });
    }

    public void GetDisplayNameShouldReturnAppropriateName()
    {
        var dataRowAttribute = new DataRowAttribute(null);

        var dummyTestClass = new DummyTestClass();
        MethodInfo testMethodInfo = dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("DataRowTestMethod")!;

        string?[] data = ["First", "Second", null];
        string?[] data1 = [null, "First", "Second"];
        string?[] data2 = ["First", null, "Second"];

        string? displayName = dataRowAttribute.GetDisplayName(testMethodInfo, data);
        displayName.Should().Be("DataRowTestMethod (\"First\",\"Second\",null)");

        displayName = dataRowAttribute.GetDisplayName(testMethodInfo, data1);
        displayName.Should().Be("DataRowTestMethod (null,\"First\",\"Second\")");

        displayName = dataRowAttribute.GetDisplayName(testMethodInfo, data2);
        displayName.Should().Be("DataRowTestMethod (\"First\",null,\"Second\")");
    }

    public void GetDisplayNameShouldReturnSpecifiedDisplayName()
    {
        var dataRowAttribute = new DataRowAttribute(null)
        {
            DisplayName = "DataRowTestWithDisplayName",
        };

        var dummyTestClass = new DummyTestClass();
        MethodInfo testMethodInfo = dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("DataRowTestMethod")!;

        string?[] data = ["First", "Second", null];

        string? displayName = dataRowAttribute.GetDisplayName(testMethodInfo, data);
        displayName.Should().Be("DataRowTestWithDisplayName");
    }

    public void GetDisplayNamePreservesSingleObjectArrayBeforeTrailingCancellationToken()
    {
        MethodInfo method = typeof(DataRowAttributeTests).GetMethod(nameof(SingleArrayAndToken), BindingFlags.Static | BindingFlags.NonPublic)!;
        DataRowAttribute attribute = new();

        attribute.GetDisplayName(method, [7, "array"]).Should().Be("SingleArrayAndToken ([7,\"array\"])");
        attribute.GetDisplayName(method, []).Should().Be("SingleArrayAndToken ([])");
    }

    public void GetDisplayNameRecognizesExplicitCancellationTokenInObjectArrayRows()
    {
        MethodInfo method = typeof(DataRowAttributeTests).GetMethod(nameof(SingleArrayAndToken), BindingFlags.Static | BindingFlags.NonPublic)!;
        DataRowAttribute attribute = new();

        attribute.GetDisplayName(method, [new object?[] { 7, "array" }, null]).Should().Be("SingleArrayAndToken ([7,\"array\"],null)");
        attribute.GetDisplayName(method, [new object?[] { 7, "array" }, "not a token"]).Should().Be("SingleArrayAndToken ([[7,\"array\"],\"not a token\"])");

        // A null first argument fits the array parameter; a non-array first argument does not.
        attribute.GetDisplayName(method, [null, null]).Should().Be("SingleArrayAndToken (null,null)");
        attribute.GetDisplayName(method, [42, null]).Should().Be("SingleArrayAndToken ([42,null])");
    }

    public void GetDisplayNameWithInjectedTokenKeepsOrdinaryDataFormatting()
    {
        MethodInfo method = typeof(DataRowAttributeTests).GetMethod(nameof(OrdinaryDataAndToken), BindingFlags.Static | BindingFlags.NonPublic)!;
        DataRowAttribute attribute = new();

        attribute.GetDisplayName(method, [7, "array"]).Should().Be("OrdinaryDataAndToken (7,\"array\")");
    }

    public void GetDisplayNameOnlyWrapsRowForSingleObjectArrayParameter()
    {
        // Fresh ReflectionTestMethodInfo instances bypass the per-MethodInfo parameter cache.
        DataRowAttribute attribute = new();
        var singleInt = new ReflectionTestMethodInfo(
            typeof(DataRowAttributeTests).GetMethod(nameof(SingleIntParameter), BindingFlags.Static | BindingFlags.NonPublic)!,
            "Single int");
        var singleArray = new ReflectionTestMethodInfo(
            typeof(DataRowAttributeTests).GetMethod(nameof(SingleArrayAndToken), BindingFlags.Static | BindingFlags.NonPublic)!,
            "Single array");

        attribute.GetDisplayName(singleInt, [5]).Should().Be("Single int (5)");
        attribute.GetDisplayName(singleArray, [7, "array"]).Should().Be("Single array ([7,\"array\"])");
    }

    private static void SingleIntParameter(int value)
    {
    }

    private static void SingleArrayAndToken(object?[] data, CancellationToken token)
    {
    }

    private static void OrdinaryDataAndToken(int number, string text, CancellationToken token)
    {
    }

    public void GetDisplayNameWithArgumentsDisplayNameKeepsMethodName()
    {
        var attribute = new DataRowAttribute(string.Empty) { ArgumentsDisplayName = "empty input" };
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

        attribute.GetDisplayName(methodInfo, attribute.Data).Should().Be("DataRowTestMethod (empty input)");
        attribute.GetDisplayName(methodInfo, null).Should().Be("DataRowTestMethod (empty input)");
    }

    public void GetDisplayNameWithArgumentsDisplayNameKeepsMethodDisplayName()
    {
        var attribute = new DataRowAttribute(string.Empty) { ArgumentsDisplayName = "empty input" };
        var methodInfo = new ReflectionTestMethodInfo(
            typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!,
            "Friendly method");

        attribute.GetDisplayName(methodInfo, attribute.Data).Should().Be("Friendly method (empty input)");
    }

    public void GetDisplayNameFullNameTakesPrecedenceOverArgumentsDisplayName()
    {
        var attribute = new DataRowAttribute(string.Empty)
        {
            DisplayName = "Functional Case FC100.1",
            ArgumentsDisplayName = "empty input",
        };
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

        attribute.GetDisplayName(methodInfo, attribute.Data).Should().Be("Functional Case FC100.1");
    }

    public void GetDisplayNameBlankFullNamesAllowArgumentsDisplayName()
    {
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;
        foreach (string? fullName in new string?[] { null, string.Empty, " \t" })
        {
            var attribute = new DataRowAttribute(string.Empty) { DisplayName = fullName, ArgumentsDisplayName = "empty input" };

            attribute.GetDisplayName(methodInfo, attribute.Data).Should().Be("DataRowTestMethod (empty input)");
        }
    }

    public void GetDisplayNameBlankArgumentsDisplayNamesKeepDefaultNaming()
    {
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;
        foreach (string? label in new string?[] { null, string.Empty, " \t" })
        {
            var attribute = new DataRowAttribute(string.Empty) { ArgumentsDisplayName = label };

            attribute.GetDisplayName(methodInfo, attribute.Data).Should().Be("DataRowTestMethod (\"\")");
            attribute.GetDisplayName(methodInfo, null).Should().BeNull();
        }
    }

    public void GetDisplayNameArgumentsDisplayNameIsVerbatim()
    {
        var attribute = new DataRowAttribute(string.Empty) { ArgumentsDisplayName = " {m} {a} \"label\" " };
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

        attribute.GetDisplayName(methodInfo, attribute.Data).Should().Be("DataRowTestMethod ( {m} {a} \"label\" )");
    }

    public void GetDisplayNameArgumentsDisplayNameWorksThroughTestDataSource()
    {
        var attribute = new DataRowAttribute(7) { ArgumentsDisplayName = "label" };
        ITestDataSource dataSource = attribute;
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

        dataSource.GetDisplayName(methodInfo, attribute.Data).Should().Be("DataRowTestMethod (label)");
        dataSource.GetData(methodInfo).Should().ContainSingle().Which.Should().Equal(7);
    }

    public void GetDisplayNameArgumentsDisplayNameHonorsOverride()
    {
        var attribute = new DummyDataRowAttribute { ArgumentsDisplayName = "label" };
        ITestDataSource dataSource = attribute;
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

        dataSource.GetDisplayName(methodInfo, attribute.Data).Should().Be("Overridden DisplayName");
    }

    public void GetDisplayNameArgumentsDisplayNameRefreshesLocalizedFormat()
    {
        CultureInfo previousUICulture = CultureInfo.CurrentUICulture;
        try
        {
            var attribute = new DataRowAttribute(string.Empty) { ArgumentsDisplayName = "label" };
            MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            attribute.GetDisplayName(methodInfo, attribute.Data).Should().Be("DataRowTestMethod (label)");

            CultureInfo.CurrentUICulture = new CultureInfo("ko-KR");
            attribute.GetDisplayName(methodInfo, attribute.Data).Should().Be("DataRowTestMethod(label)");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUICulture;
        }
    }

    public void GetDisplayNameForArrayOfOneItem()
    {
        // Arrange
        var dataRow = new DataRowAttribute(["a"]);
        var methodInfoMock = new Mock<MethodInfo>();
        methodInfoMock.SetupGet(x => x.Name).Returns("MyMethod");

        // Act
        string? displayName = dataRow.GetDisplayName(methodInfoMock.Object, dataRow.Data);

        // Assert
        displayName.Should().Be("MyMethod ([\"a\"])");
    }

    public void GetDisplayName_AfterOverriding_GetsTheNewDisplayName()
    {
        var attribute = new DummyDataRowAttribute();
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

        attribute.GetDisplayName(methodInfo, attribute.Data).Should().Be("Overridden DisplayName");
    }

    public void GetDisplayNameForArrayOfMultipleItems()
    {
        // Arrange
        var dataRow = new DataRowAttribute(["a", "b", "c"]);
        var methodInfoMock = new Mock<MethodInfo>();
        methodInfoMock.SetupGet(x => x.Name).Returns("MyMethod");

        // Act
        string? displayName = dataRow.GetDisplayName(methodInfoMock.Object, dataRow.Data);

        // Assert
        displayName.Should().Be("MyMethod ([\"a\",\"b\",\"c\"])");
    }

    public void GetDisplayNameForMultipleArraysOfOneItem()
    {
        // Arrange
        var dataRow = new DataRowAttribute(new[] { "a" }, new[] { "1" });
        var methodInfoMock = new Mock<MethodInfo>();
        methodInfoMock.SetupGet(x => x.Name).Returns("MyMethod");

        // Act
        string? displayName = dataRow.GetDisplayName(methodInfoMock.Object, dataRow.Data);

        // Assert
        displayName.Should().Be("MyMethod ([\"a\"],[\"1\"])");
    }

    public void GetDisplayNameForMultipleArraysOfMultipleItems()
    {
        // Arrange
        var dataRow = new DataRowAttribute(new[] { "a", "b", "c" }, new[] { "1", "2", "3" });
        var methodInfoMock = new Mock<MethodInfo>();
        methodInfoMock.SetupGet(x => x.Name).Returns("MyMethod");

        // Act
        string? displayName = dataRow.GetDisplayName(methodInfoMock.Object, dataRow.Data);

        // Assert
        displayName.Should().Be("MyMethod ([\"a\",\"b\",\"c\"],[\"1\",\"2\",\"3\"])");
    }

    public void GetDisplayNameForMultipleArraysOfMultipleItemsValueTypes()
    {
        // Arrange
        var dataRow = new DataRowAttribute(new[] { 1, 2, 3 }, new[] { 4, 5, 6 });
        var methodInfoMock = new Mock<MethodInfo>();
        methodInfoMock.SetupGet(x => x.Name).Returns("MyMethod");

        // Act
        string? displayName = dataRow.GetDisplayName(methodInfoMock.Object, dataRow.Data);

        // Assert
        displayName.Should().Be("MyMethod ([1,2,3],[4,5,6])");
    }

    public void GetDisplayNameForMultipleArraysOfArraysOfMultipleItems()
    {
        // Arrange
        var dataRow = new DataRowAttribute(new[] { ["a", "b", "c"], ["d", "e", "f"], new[] { "gh", "ij", "kl" } }, new[] { 'm', 'n', 'o' }, new[] { ["1", "2", "3"], ["4", "5", "6"], new[] { "7", "8", "9" } });
        var methodInfoMock = new Mock<MethodInfo>();
        methodInfoMock.SetupGet(x => x.Name).Returns("MyMethod");

        // Act
        string? displayName = dataRow.GetDisplayName(methodInfoMock.Object, dataRow.Data);

        // Assert
        displayName.Should().Be("MyMethod ([[\"a\",\"b\",\"c\"],[\"d\",\"e\",\"f\"],[\"gh\",\"ij\",\"kl\"]],['m','n','o'],[[\"1\",\"2\",\"3\"],[\"4\",\"5\",\"6\"],[\"7\",\"8\",\"9\"]])");
    }

    public void GetDisplayNameTreatsDataAsOneArrayForSingleObjectArrayParameter()
    {
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowObjectArrayTestMethod))!;

        string? displayName = new DataRowAttribute().GetDisplayName(methodInfo, ["a", null, 'b']);

        displayName.Should().Be("DataRowObjectArrayTestMethod ([\"a\",null,'b'])");
    }

    public void GetDisplayNameEscapesStringAndCharacterContents()
    {
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

        string? displayName = new DataRowAttribute().GetDisplayName(
            methodInfo,
            ["quote\"\\\0\a\b\f\n\r\t\v\u001F\u2028\u2029", '\'', '\\', '\n', '\u001F', '\uD800']);

        displayName.Should().Be(
            "DataRowTestMethod (\"quote\\\"\\\\\\0\\a\\b\\f\\n\\r\\t\\v\\u001F\\u2028\\u2029\",'\\'','\\\\','\\n','\\u001F','\\uD800')");
    }

    public void GetDisplayNameEscapesUnpairedSurrogatesAndPreservesValidSurrogatePairs()
    {
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

        string? displayName = new DataRowAttribute().GetDisplayName(methodInfo, ["\uD800", "\uDC00", "\uDC00\uD800", "😀"]);

        displayName.Should().Be("DataRowTestMethod (\"\\uD800\",\"\\uDC00\",\"\\uDC00\\uD800\",\"😀\")");
    }

    public void GetDisplayNameDistinguishesControlCharactersFromLiteralEscapeSequences()
    {
        MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

        string? displayName = new DataRowAttribute().GetDisplayName(methodInfo, ["\n", "\\n", "\r\n", "\\r\\n"]);

        displayName.Should().Be("DataRowTestMethod (\"\\n\",\"\\\\n\",\"\\r\\n\",\"\\\\r\\\\n\")");
    }

    public void GetDisplayNameUsesCurrentCultureForValues()
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

            string? displayName = new DataRowAttribute().GetDisplayName(methodInfo, [1234.5m]);

            displayName.Should().Be("DataRowTestMethod (1234,5)");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    public void GetDisplayNameCapturesLocalizedFormatBeforeFormattingValues()
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUICulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;

            string? displayName = new DataRowAttribute().GetDisplayName(methodInfo, [new UICultureChangingValue()]);

            displayName.Should().Be("DataRowTestMethod (value)");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUICulture;
        }
    }

    public void GetDisplayNameRefreshesLocalizedFormatWhenUICultureChanges()
    {
        CultureInfo previousUICulture = CultureInfo.CurrentUICulture;
        try
        {
            MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;
            var attribute = new DataRowAttribute();

            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            attribute.GetDisplayName(methodInfo, ["value"]).Should().Be("DataRowTestMethod (\"value\")");

            CultureInfo.CurrentUICulture = new CultureInfo("ko-KR");
            attribute.GetDisplayName(methodInfo, ["value"]).Should().Be("DataRowTestMethod(\"value\")");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUICulture;
        }
    }

    public void GetDisplayNamePrefersFrameworkMessagesCultureOverUICulture()
    {
        CultureInfo previousUICulture = CultureInfo.CurrentUICulture;
        CultureInfo? previousResourceCulture = FrameworkMessages.Culture;
        try
        {
            MethodInfo methodInfo = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DataRowTestMethod))!;
            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            FrameworkMessages.Culture = new CultureInfo("ko-KR");

            new DataRowAttribute().GetDisplayName(methodInfo, ["value"]).Should().Be("DataRowTestMethod(\"value\")");
        }
        finally
        {
            FrameworkMessages.Culture = previousResourceCulture;
            CultureInfo.CurrentUICulture = previousUICulture;
        }
    }

    private sealed class DummyDataRowAttribute : DataRowAttribute
    {
        public override string GetDisplayName(MethodInfo methodInfo, object?[]? data) => "Overridden DisplayName";
    }

    private sealed class UICultureChangingValue
    {
        public override string ToString()
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ko-KR");

            return "value";
        }
    }
}

/// <summary>
/// The dummy test class.
/// </summary>
[TestClass]
public class DummyTestClass
{
    /// <summary>
    /// DataRow test method 1.
    /// </summary>
    [DataRow("First", "Second", null)]
    [DataRow(null, "First", "Second")]
    [DataRow("First", null, "Second")]
    [TestMethod]
    public void DataRowTestMethod()
    {
    }

    public void DataRowObjectArrayTestMethod(object?[] data)
    {
    }
}

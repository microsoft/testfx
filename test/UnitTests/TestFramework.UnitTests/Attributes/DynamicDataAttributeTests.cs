// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting.Resources;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests.Attributes;

public class DynamicDataAttributeTests : TestContainer
{
    private readonly DummyTestClass _dummyTestClass;
    private readonly MethodInfo _testMethodInfo;
    private DynamicDataAttribute _dynamicDataAttribute;

    public DynamicDataAttributeTests()
    {
        _dummyTestClass = new DummyTestClass();
        _testMethodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod1")!;
        _dynamicDataAttribute = new DynamicDataAttribute("ReusableTestDataProperty");
    }

    public void ReflectionArgumentsArePassedInSourceOrderWithoutFlatteningReturnedRows()
    {
        var attribute = new DynamicDataAttribute(nameof(ReflectionPartitionSources.Arguments), typeof(ReflectionPartitionSources), 7, "label");
        object[][] actual = attribute.GetData(_testMethodInfo).ToArray();
        actual.Should().HaveCount(2);
        actual[0].Should().Equal(7, "label");
        actual[1].Should().Equal("label", 8);
    }

    public void ReflectionScalarEnumerablesWrapEachElementAndPreserveNullAndEmptyPartitions()
    {
        foreach (string member in new[] { nameof(ReflectionPartitionSources.Scalars), nameof(ReflectionPartitionSources.ScalarMethod) })
        {
            object[][] actual = new DynamicDataAttribute(member, typeof(ReflectionPartitionSources)).GetData(_testMethodInfo).ToArray();
            actual.Should().HaveCount(3);
            actual[0].Should().Equal(17);
            actual[1].Should().HaveCount(1);
            actual[1][0].Should().BeNull();
            actual[2].Should().Equal("text");
        }

        new DynamicDataAttribute(nameof(ReflectionPartitionSources.EmptyScalars), typeof(ReflectionPartitionSources)).GetData(_testMethodInfo).Should().BeEmpty();
    }

    public void ReflectionExplicitMissingMembersAndInvalidKindReportExactSource()
    {
        foreach (DynamicDataSourceType kind in new[] { DynamicDataSourceType.Property, DynamicDataSourceType.Method, DynamicDataSourceType.Field })
        {
            var attribute = new DynamicDataAttribute("absent", typeof(ReflectionPartitionSources), kind);
            Action action = () => attribute.GetData(_testMethodInfo);
            action.Should().ThrowExactly<ArgumentNullException>().Which.ParamName.Should().Be(kind + " absent");
        }

        var invalid = new DynamicDataAttribute("invalid-kind", typeof(ReflectionPartitionSources), (DynamicDataSourceType)999);
        Action unsupported = () => invalid.GetData(_testMethodInfo);
        unsupported.Should().ThrowExactly<ArgumentNullException>().Which.ParamName.Should().Be(
            string.Format(CultureInfo.InvariantCulture, FrameworkMessages.DynamicDataValueNull, "invalid-kind", typeof(ReflectionPartitionSources).FullName));
    }

    public void ReflectionMethodsRejectInstanceOpenGenericAndParamsLayoutsBeforeInvocation()
    {
        foreach (string member in new[]
        {
            nameof(ReflectionPartitionSources.InstanceMethod),
            nameof(ReflectionPartitionSources.GenericMethod),
            nameof(ReflectionPartitionSources.ParamsMethod),
#if NET9_0_OR_GREATER
            nameof(ReflectionPartitionSources.ParamsCollection),
#endif
        })
        {
            var attribute = new DynamicDataAttribute(member, typeof(ReflectionPartitionSources), DynamicDataSourceType.Method);
            Action action = () => attribute.GetData(_testMethodInfo);
            action.Should().ThrowExactly<NotSupportedException>().Which.Message
                .Should().Contain(nameof(ReflectionPartitionSources) + "." + member);
        }
    }

    public void ReflectionPropertiesRejectInstanceOrSetterOnlyLayoutsAndPreserveInvokedExceptions()
    {
        foreach (string member in new[] { nameof(ReflectionPartitionSources.InstanceProperty), nameof(ReflectionPartitionSources.SetterOnly) })
        {
            var attribute = new DynamicDataAttribute(member, typeof(ReflectionPartitionSources), DynamicDataSourceType.Property);
            Action action = () => attribute.GetData(_testMethodInfo);
            action.Should().ThrowExactly<NotSupportedException>().Which.Message.Should().Contain(member);
        }

        foreach (string member in new[] { nameof(ReflectionPartitionSources.ThrowingProperty), nameof(ReflectionPartitionSources.ThrowingMethod) })
        {
            var attribute = new DynamicDataAttribute(member, typeof(ReflectionPartitionSources));
            Action action = () => attribute.GetData(_testMethodInfo);
            action.Should().ThrowExactly<TargetInvocationException>().Which.InnerException!
                .Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("source sentinel");
        }
    }

    public void ReflectionPlainNonEnumerableSourceCannotBeInventedAsOneScalarRow()
    {
        var attribute = new DynamicDataAttribute(nameof(ReflectionPartitionSources.NonEnumerable), typeof(ReflectionPartitionSources));
        Action action = () => attribute.GetData(_testMethodInfo);

        ArgumentNullException error = action.Should().ThrowExactly<ArgumentNullException>().Which;

        error.ParamName.Should().Be(string.Format(
            CultureInfo.InvariantCulture,
            FrameworkMessages.DynamicDataIEnumerableNull,
            nameof(ReflectionPartitionSources.NonEnumerable),
            typeof(ReflectionPartitionSources).FullName));
    }

    public void ReflectionFieldsAndPropertiesHonorStaticLayoutRegardlessOfAccessibility()
    {
        var instanceField = new DynamicDataAttribute(nameof(ReflectionPartitionSources.InstanceField), typeof(ReflectionPartitionSources), DynamicDataSourceType.Field);
        Action action = () => instanceField.GetData(_testMethodInfo);
        action.Should().ThrowExactly<NotSupportedException>().Which.Message
            .Should().Contain(typeof(ReflectionPartitionSources).FullName + "." + nameof(ReflectionPartitionSources.InstanceField));

        var privateProperty = new DynamicDataAttribute("PrivateProperty", typeof(ReflectionPartitionSources), DynamicDataSourceType.Property);
        object[][] rows = privateProperty.GetData(_testMethodInfo).ToArray();
        rows.Should().ContainSingle().Which.Should().Equal(42);
    }

    public void GetDisplayNameReportsMissingOrInvalidDisplayNameMethod()
    {
        _dynamicDataAttribute.DynamicDataDisplayName = "MissingCustomDynamicDataDisplayName";
        Action missing = () => _dynamicDataAttribute.GetDisplayName(_testMethodInfo, [1]);
        missing.Should().ThrowExactly<ArgumentNullException>().Which.ParamName.Should().Be("Method MissingCustomDynamicDataDisplayName");

        _dynamicDataAttribute.DynamicDataDisplayName = "GetDynamicDataDisplayNameWithMissingParameters";
        Action invalid = () => _dynamicDataAttribute.GetDisplayName(_testMethodInfo, [1]);
        invalid.Should().ThrowExactly<ArgumentNullException>().Which.ParamName.Should().Be(string.Format(
            CultureInfo.InvariantCulture,
            FrameworkMessages.DynamicDataDisplayName,
            "GetDynamicDataDisplayNameWithMissingParameters",
            nameof(String),
            "MethodInfo, Object[]"));
    }

    public void EmptyDataSourceContainerTypeDefaultsToTestMethodDeclaringType()
    {
        ITestDataSourceEmptyDataSourceExceptionInfo info = new DynamicDataAttribute("ReusableTestDataProperty");

        info.GetPropertyOrMethodContainerTypeNameForEmptyDataSourceException(_testMethodInfo).Should().Be(typeof(DummyTestClass).FullName);
        info.GetPropertyOrMethodNameForEmptyDataSourceException().Should().Be("ReusableTestDataProperty");
    }

    private sealed class ReflectionPartitionSources
    {
#pragma warning disable SA1401 // Fields should be private - an instance field layout is what is under test.
        public readonly int InstanceField = 1;
#pragma warning restore SA1401

#pragma warning disable IDE0051 // Accessed through DynamicData reflection.
        private static IEnumerable<object[]> PrivateProperty => [[42]];
#pragma warning restore IDE0051

        public static IEnumerable<object[]> Arguments(int number, string label) => [[number, label], [label, number + 1]];

        public static IEnumerable Scalars => new object?[] { 17, null, "text" };

        public static IEnumerable ScalarMethod() => new object?[] { 17, null, "text" };

        public static IEnumerable EmptyScalars => Array.Empty<int>();

        public static object NonEnumerable => new();

        public IEnumerable<object[]> InstanceMethod() => throw new InvalidOperationException("Must be rejected before invocation.");

        public static IEnumerable<object[]> GenericMethod<T>() => throw new InvalidOperationException("Must be rejected before invocation.");

        public static IEnumerable<object[]> ParamsMethod(params int[] values) => throw new InvalidOperationException("Must be rejected before invocation.");

#if NET9_0_OR_GREATER
        public static IEnumerable<object[]> ParamsCollection(params IEnumerable<int> values) => throw new InvalidOperationException("Must be rejected before invocation.");
#endif

        public IEnumerable<object[]> InstanceProperty => throw new InvalidOperationException("Must be rejected before invocation.");

        public static IEnumerable<object[]> SetterOnly
        {
            set
            {
                _ = value;
                throw new InvalidOperationException("Must be rejected before invocation.");
            }
        }

        public static IEnumerable<object[]> ThrowingProperty => throw new InvalidOperationException("source sentinel");

        public static IEnumerable<object[]> ThrowingMethod() => throw new InvalidOperationException("source sentinel");
    }

    public void GetDataShouldThrowExceptionIfInvalidPropertyNameIsSpecifiedOrPropertyDoesNotExist()
    {
        _dynamicDataAttribute = new DynamicDataAttribute("ABC");
        Action action = () => _dynamicDataAttribute.GetData(_testMethodInfo);
        action.Should().Throw<InvalidOperationException>()
            .WithMessage(string.Format(CultureInfo.InvariantCulture, FrameworkMessages.DynamicDataSourceShouldExistAndBeValid, "ABC", _testMethodInfo.DeclaringType!.FullName));
    }

    public void GetDataShouldReadDataFromProperty()
    {
        MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod1")!;
        _dynamicDataAttribute = new DynamicDataAttribute("ReusableTestDataProperty");
        IEnumerable<object[]> data = _dynamicDataAttribute.GetData(methodInfo);
        data.Should().NotBeNull();
        data.ToList().Should().HaveCount(2);
    }

    public void GetDataShouldReadDataFromPropertyInDifferentClass()
    {
        MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod1")!;
        _dynamicDataAttribute = new DynamicDataAttribute("ReusableTestDataProperty2", typeof(DummyTestClass2));
        IEnumerable<object[]> data = _dynamicDataAttribute.GetData(methodInfo);
        data.Should().NotBeNull();
        data.ToList().Should().HaveCount(2);
    }

    public void GetDataShouldReadDataFromMethod()
    {
        MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod2")!;
        _dynamicDataAttribute = new DynamicDataAttribute("ReusableTestDataMethod", DynamicDataSourceType.Method);
        IEnumerable<object[]> data = _dynamicDataAttribute.GetData(methodInfo);
        data.Should().NotBeNull();
        data.ToList().Should().HaveCount(2);
    }

    public void GetDataShouldReadDataFromMethodInDifferentClass()
    {
        MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod2")!;
        _dynamicDataAttribute = new DynamicDataAttribute("ReusableTestDataMethod2", typeof(DummyTestClass2), DynamicDataSourceType.Method);
        IEnumerable<object[]> data = _dynamicDataAttribute.GetData(methodInfo);
        data.Should().NotBeNull();
        data.ToList().Should().HaveCount(2);
    }

    public void GetDataShouldThrowExceptionIfPropertyReturnsNull()
    {
        Action action = () =>
        {
            MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod4")!;
            _dynamicDataAttribute = new DynamicDataAttribute("NullProperty", typeof(DummyTestClass));
            _dynamicDataAttribute.GetData(methodInfo);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDataShouldNotThrowExceptionIfPropertyReturnsEmpty()
    {
        MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod5")!;
        _dynamicDataAttribute = new DynamicDataAttribute("EmptyProperty", typeof(DummyTestClass));
        IEnumerable<object[]> data = _dynamicDataAttribute.GetData(methodInfo);
        // The callers in AssemblyEnumerator and TestMethodRunner are responsible
        // for throwing an exception if data is empty and ConsiderEmptyDataSourceAsInconclusive is false.
        data.Should().BeEmpty();
    }

    public void GetDataShouldThrowExceptionIfPropertyDoesNotReturnCorrectType()
    {
        Action action = () =>
        {
            MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod3")!;
            _dynamicDataAttribute = new DynamicDataAttribute("WrongDataTypeProperty", typeof(DummyTestClass));
            _dynamicDataAttribute.GetData(methodInfo);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDisplayNameShouldReturnDisplayName()
    {
        object[] data = [1, 2, 3];

        string? displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        displayName.Should().Be("TestMethod1 (1,2,3)");
    }

    public void GetDisplayNameShouldReturnDisplayNameWithDynamicDataDisplayName()
    {
        object[] data = [1, 2, 3];

        _dynamicDataAttribute.DynamicDataDisplayName = "GetCustomDynamicDataDisplayName";
        string? displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        displayName.Should().Be("DynamicDataTestWithDisplayName TestMethod1 with 3 parameters");
    }

    public void GetDisplayNameShouldReturnDisplayNameWithDynamicDataDisplayNameInDifferentClass()
    {
        object[] data = [1, 2, 3];

        _dynamicDataAttribute.DynamicDataDisplayName = "GetCustomDynamicDataDisplayName2";
        _dynamicDataAttribute.DynamicDataDisplayNameDeclaringType = typeof(DummyTestClass2);
        string? displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        displayName.Should().Be("DynamicDataTestWithDisplayName TestMethod1 with 3 parameters");
    }

    public void GetDisplayNameShouldThrowExceptionWithDynamicDataDisplayNameMethodMissingParameters()
    {
        Action action = () =>
        {
            object[] data = [1, 2, 3];

            _dynamicDataAttribute.DynamicDataDisplayName = "GetDynamicDataDisplayNameWithMissingParameters";
            _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDisplayNameShouldThrowExceptionWithDynamicDataDisplayNameMethodInvalidReturnType()
    {
        Action action = () =>
        {
            object[] data = [1, 2, 3];

            _dynamicDataAttribute.DynamicDataDisplayName = "GetDynamicDataDisplayNameWithInvalidReturnType";
            _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDisplayNameShouldThrowExceptionWithDynamicDataDisplayNameMethodInvalidFirstParameterType()
    {
        Action action = () =>
        {
            object[] data = [1, 2, 3];

            _dynamicDataAttribute.DynamicDataDisplayName = "GetDynamicDataDisplayNameWithInvalidFirstParameterType";
            _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDisplayNameShouldThrowExceptionWithDynamicDataDisplayNameMethodInvalidSecondParameterType()
    {
        Action action = () =>
        {
            object[] data = [1, 2, 3];

            _dynamicDataAttribute.DynamicDataDisplayName = "GetDynamicDataDisplayNameWithInvalidSecondParameterType";
            _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDisplayNameShouldThrowExceptionWithDynamicDataDisplayNameMethodNonStatic()
    {
        Action action = () =>
        {
            object[] data = [1, 2, 3];

            _dynamicDataAttribute.DynamicDataDisplayName = "GetDynamicDataDisplayNameNonStatic";
            _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDisplayNameShouldThrowExceptionWithDynamicDataDisplayNameMethodPrivate()
    {
        Action action = () =>
        {
            object[] data = [1, 2, 3];

            _dynamicDataAttribute.DynamicDataDisplayName = "GetDynamicDataDisplayNamePrivate";
            _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDisplayNameShouldThrowExceptionWithMissingDynamicDataDisplayNameMethod()
    {
        Action action = () =>
        {
            object[] data = [1, 2, 3];

            _dynamicDataAttribute.DynamicDataDisplayName = "MissingCustomDynamicDataDisplayName";
            _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDisplayNameShouldReturnEmptyStringIfDataIsNull()
    {
        string? displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, null);
        displayName.Should().BeNull();
    }

    public void GetDisplayNameHandlesNullValues()
    {
        string?[] data = ["value1", "value2", null];
        string?[] data1 = [null, "value1", "value2"];
        string?[] data2 = ["value1", null, "value2"];

        string? displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data);
        displayName.Should().Be("TestMethod1 (\"value1\",\"value2\",null)");

        displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data1);
        displayName.Should().Be("TestMethod1 (null,\"value1\",\"value2\")");

        displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, data2);
        displayName.Should().Be("TestMethod1 (\"value1\",null,\"value2\")");
    }

    public void GetDisplayNameForArrayOfMultipleItems()
    {
        string? displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, [new[] { "a", "b", "c" }]);
        displayName.Should().Be("TestMethod1 ([\"a\",\"b\",\"c\"])");
    }

    public void GetDisplayNameForMultipleArraysOfOneItem()
    {
        string? displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, [new[] { "a" }, new[] { "1" }]);
        displayName.Should().Be("TestMethod1 ([\"a\"],[\"1\"])");
    }

    public void GetDisplayNameForMultipleArraysOfMultipleItems()
    {
        string? displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, [new[] { "a", "b", "c" }, new[] { "1", "2", "3" }]);
        displayName.Should().Be("TestMethod1 ([\"a\",\"b\",\"c\"],[\"1\",\"2\",\"3\"])");
    }

    public void GetDisplayNameForMultipleArraysOfMultipleItemsValueTypes()
    {
        string? displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, [new[] { 1, 2, 3 }, new[] { 4, 5, 6 }]);
        displayName.Should().Be("TestMethod1 ([1,2,3],[4,5,6])");
    }

    public void GetDisplayNameForMultipleArraysOfArraysOfMultipleItems()
    {
        string? displayName = _dynamicDataAttribute.GetDisplayName(_testMethodInfo, [new[] { ["a", "b", "c"], ["d", "e", "f"], new[] { "gh", "ij", "kl" } }, new[] { 'm', 'n', 'o' }, new[] { ["1", "2", "3"], ["4", "5", "6"], new[] { "7", "8", "9" } }]);
        displayName.Should().Be("TestMethod1 ([[\"a\",\"b\",\"c\"],[\"d\",\"e\",\"f\"],[\"gh\",\"ij\",\"kl\"]],['m','n','o'],[[\"1\",\"2\",\"3\"],[\"4\",\"5\",\"6\"],[\"7\",\"8\",\"9\"]])");
    }

    public void DynamicDataSource_WithTuple_Works()
    {
        MethodInfo testMethodInfo = new TestClassTupleData().GetType().GetTypeInfo().GetDeclaredMethod(nameof(TestClassTupleData.DynamicDataTestWithTuple))!;
        object[][] expectedRows = [[Tuple.Create(0, "0")], [Tuple.Create(1, "1")]];
        var dynamicDataAttribute = new DynamicDataAttribute(nameof(TestClassTupleData.DataWithTuple), typeof(TestClassTupleData));
        dynamicDataAttribute.GetData(testMethodInfo).Should().BeEquivalentTo(expectedRows, options => options.WithStrictOrdering());

        dynamicDataAttribute = new DynamicDataAttribute(nameof(TestClassTupleData.GetDataWithTuple), typeof(TestClassTupleData), DynamicDataSourceType.Method);
        dynamicDataAttribute.GetData(testMethodInfo).Should().BeEquivalentTo(expectedRows, options => options.WithStrictOrdering());
    }

    public void DynamicDataSource_WithValueTuple_Works()
    {
        MethodInfo testMethodInfo = new TestClassTupleData().GetType().GetTypeInfo().GetDeclaredMethod(nameof(TestClassTupleData.DynamicDataTestWithTuple))!;
        object[][] expectedRows = [[(0, "0")], [(1, "1")]];
        var dynamicDataAttribute = new DynamicDataAttribute(nameof(TestClassTupleData.DataWithValueTuple), typeof(TestClassTupleData));
        dynamicDataAttribute.GetData(testMethodInfo).Should().BeEquivalentTo(expectedRows, options => options.WithStrictOrdering());

        dynamicDataAttribute = new DynamicDataAttribute(nameof(TestClassTupleData.GetDataWithValueTuple), typeof(TestClassTupleData), DynamicDataSourceType.Method);
        dynamicDataAttribute.GetData(testMethodInfo).Should().BeEquivalentTo(expectedRows, options => options.WithStrictOrdering());
    }

    public void DynamicDataSource_WithValueTupleWithTupleSyntax_Works()
    {
        MethodInfo testMethodInfo = new TestClassTupleData().GetType().GetTypeInfo().GetDeclaredMethod(nameof(TestClassTupleData.DynamicDataTestWithTuple))!;
        object[][] expectedRows = [[(0, "0")], [(1, "1")]];
        var dynamicDataAttribute = new DynamicDataAttribute(nameof(TestClassTupleData.DataWithValueTupleWithTupleSyntax), typeof(TestClassTupleData));
        dynamicDataAttribute.GetData(testMethodInfo).Should().BeEquivalentTo(expectedRows, options => options.WithStrictOrdering());

        dynamicDataAttribute = new DynamicDataAttribute(nameof(TestClassTupleData.GetDataWithValueTupleWithTupleSyntax), typeof(TestClassTupleData), DynamicDataSourceType.Method);
        dynamicDataAttribute.GetData(testMethodInfo).Should().BeEquivalentTo(expectedRows, options => options.WithStrictOrdering());
    }

    public void GetDataShouldReadDataFromField()
    {
        MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod1")!;
        _dynamicDataAttribute = new DynamicDataAttribute("ReusableTestDataField", DynamicDataSourceType.Field);
        IEnumerable<object[]> data = _dynamicDataAttribute.GetData(methodInfo);
        data.Should().NotBeNull();
        data.ToList().Should().HaveCount(2);
    }

    public void GetDataShouldReadDataFromFieldInDifferentClass()
    {
        MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod1")!;
        _dynamicDataAttribute = new DynamicDataAttribute("ReusableTestDataField2", typeof(DummyTestClass2), DynamicDataSourceType.Field);
        IEnumerable<object[]> data = _dynamicDataAttribute.GetData(methodInfo);
        data.Should().NotBeNull();
        data.ToList().Should().HaveCount(2);
    }

    public void GetDataShouldReadDataFromFieldInAutoDetectMode()
    {
        MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod1")!;
        _dynamicDataAttribute = new DynamicDataAttribute("ReusableTestDataField");
        IEnumerable<object[]> data = _dynamicDataAttribute.GetData(methodInfo);
        data.Should().NotBeNull();
        data.ToList().Should().HaveCount(2);
    }

    public void GetDataShouldThrowExceptionIfFieldReturnsNull()
    {
        Action action = () =>
        {
            MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod1")!;
            _dynamicDataAttribute = new DynamicDataAttribute("NullField", typeof(DummyTestClass), DynamicDataSourceType.Field);
            _dynamicDataAttribute.GetData(methodInfo);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDataShouldNotThrowExceptionIfFieldReturnsEmpty()
    {
        MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod1")!;
        _dynamicDataAttribute = new DynamicDataAttribute("EmptyField", typeof(DummyTestClass), DynamicDataSourceType.Field);
        IEnumerable<object[]> data = _dynamicDataAttribute.GetData(methodInfo);
        // The callers in AssemblyEnumerator and TestMethodRunner are responsible
        // for throwing an exception if data is empty and ConsiderEmptyDataSourceAsInconclusive is false.
        data.Should().BeEmpty();
    }

    public void GetDataShouldThrowExceptionIfFieldDoesNotReturnCorrectType()
    {
        Action action = () =>
        {
            MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod1")!;
            _dynamicDataAttribute = new DynamicDataAttribute("WrongDataTypeField", typeof(DummyTestClass), DynamicDataSourceType.Field);
            _dynamicDataAttribute.GetData(methodInfo);
        };
        action.Should().Throw<ArgumentNullException>();
    }

    public void GetDataShouldThrowExceptionIfFieldIsNotStatic()
    {
        Action action = () =>
        {
            MethodInfo methodInfo = _dummyTestClass.GetType().GetTypeInfo().GetDeclaredMethod("TestMethod1")!;
            _dynamicDataAttribute = new DynamicDataAttribute("NonStaticField", typeof(DummyTestClass), DynamicDataSourceType.Field);
            _dynamicDataAttribute.GetData(methodInfo);
        };
        action.Should().Throw<NotSupportedException>();
    }

    /// <summary>
    /// The dummy test class.
    /// </summary>
    [TestClass]
    [SuppressMessage("StyleCop.CSharp.MaintainabilityRules", "SA1401:Fields should be private", Justification = "Test use case")]
    internal class DummyTestClass
    {
        /// <summary>
        /// Gets the reusable test data property.
        /// </summary>
        public static IEnumerable<object[]> ReusableTestDataProperty => [[1, 2, 3], [4, 5, 6]];

        /// <summary>
        /// Gets the null test data property.
        /// </summary>
        public static IEnumerable<object[]> NullProperty => null!;

        /// <summary>
        /// Gets the empty test data property.
        /// </summary>
        public static IEnumerable<object[]> EmptyProperty => [];

        /// <summary>
        /// Gets the wrong test data property i.e. Property returning something other than
        /// expected data type of <see cref="IEnumerable{T}"/>.
        /// </summary>
        public static string WrongDataTypeProperty => "Dummy";

        /// <summary>
        /// The reusable test data field.
        /// </summary>
        public static IEnumerable<object[]> ReusableTestDataField = [[1, 2, 3], [4, 5, 6]];

        /// <summary>
        /// The null test data field.
        /// </summary>
        public static IEnumerable<object[]> NullField = null!;

        /// <summary>
        /// The empty test data field.
        /// </summary>
        public static IEnumerable<object[]> EmptyField = [];

        /// <summary>
        /// The wrong test data field i.e. Field returning something other than
        /// expected data type of <see cref="IEnumerable{T}"/>.
        /// </summary>
        public static string WrongDataTypeField = "Dummy";

        /// <summary>
        /// Non-static field that should cause an error.
        /// </summary>
        public IEnumerable<object[]> NonStaticField = [[1, 2, 3]];

        /// <summary>
        /// The reusable test data method.
        /// </summary>
        /// <returns>
        /// The <see cref="IEnumerable{T}"/>.
        /// </returns>
        public static IEnumerable<object[]> ReusableTestDataMethod() => [[1, 2, 3], [4, 5, 6]];

        /// <summary>
        /// The custom display name method.
        /// </summary>
        /// <param name="methodInfo">
        /// The method info of test method.
        /// </param>
        /// <param name="data">
        /// The test data which is passed to test method.
        /// </param>
        /// <returns>
        /// The <see cref="string"/>.
        /// </returns>
        public static string GetCustomDynamicDataDisplayName(MethodInfo methodInfo, object[] data)
            => $"DynamicDataTestWithDisplayName {methodInfo.Name} with {data.Length} parameters";

        /// <summary>
        /// Custom display name method with missing parameters.
        /// </summary>
        /// <returns>
        /// The <see cref="string"/>.
        /// </returns>
        public static string GetDynamicDataDisplayNameWithMissingParameters() => throw new InvalidOperationException();

        /// <summary>
        /// Custom display name method with invalid return type.
        /// </summary>
        public static void GetDynamicDataDisplayNameWithInvalidReturnType() => throw new InvalidOperationException();

        /// <summary>
        /// Custom display name method with invalid first parameter type.
        /// </summary>
        /// <param name="methodInfo">
        /// The method info of test method.
        /// </param>
        /// <param name="data">
        /// The test data which is passed to test method.
        /// </param>
        /// <returns>
        /// The <see cref="string"/>.
        /// </returns>
        public static string GetDynamicDataDisplayNameWithInvalidFirstParameterType(string methodInfo, object[] data) => throw new InvalidOperationException();

        /// <summary>
        /// Custom display name method with invalid second parameter.
        /// </summary>
        /// <param name="methodInfo">
        /// The method info of test method.
        /// </param>
        /// <param name="data">
        /// The test data which is passed to test method.
        /// </param>
        /// <returns>
        /// The <see cref="string"/>.
        /// </returns>
        public static string GetDynamicDataDisplayNameWithInvalidSecondParameterType(MethodInfo methodInfo, string data) => throw new InvalidOperationException();

        /// <summary>
        /// Custom display name method that is not static.
        /// </summary>
        /// <param name="methodInfo">
        /// The method info of test method.
        /// </param>
        /// <param name="data">
        /// The test data which is passed to test method.
        /// </param>
        /// <returns>
        /// The <see cref="string"/>.
        /// </returns>
        public string GetDynamicDataDisplayNameNonStatic(MethodInfo methodInfo, object[] data) => throw new InvalidOperationException();

        /// <summary>
        /// The test method 1.
        /// </summary>
        [TestMethod]
        [DynamicData("ReusableTestDataProperty")]
        public void TestMethod1()
        {
        }

        /// <summary>
        /// The test method 2.
        /// </summary>
        [TestMethod]
        [DynamicData("ReusableTestDataMethod")]
        public void TestMethod2()
        {
        }

        /// <summary>
        /// The test method 3.
        /// </summary>
        [TestMethod]
        [DynamicData("WrongDataTypeProperty")]
        public void TestMethod3()
        {
        }

        /// <summary>
        /// The test method 4.
        /// </summary>
        [TestMethod]
        [DynamicData("NullProperty")]
        public void TestMethod4()
        {
        }

        /// <summary>
        /// The test method 5.
        /// </summary>
        [TestMethod]
        [DynamicData("EmptyProperty")]
        public void TestMethod5()
        {
        }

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

        /// <summary>
        /// Custom display name method that is private.
        /// </summary>
        /// <param name="methodInfo">
        /// The method info of test method.
        /// </param>
        /// <param name="data">
        /// The test data which is passed to test method.
        /// </param>
        /// <returns>
        /// The <see cref="string"/>.
        /// </returns>
#pragma warning disable IDE0051 // Remove unused private members
        private static string GetDynamicDataDisplayNamePrivate(MethodInfo methodInfo, object[] data) => throw new InvalidOperationException();
    }

    [SuppressMessage("StyleCop.CSharp.MaintainabilityRules", "SA1401:Fields should be private", Justification = "For testing the use case")]
    [SuppressMessage("Usage", "CA2211:Non-constant fields should not be visible", Justification = "For testing the use case")]
    public class DummyTestClass2
    {
        /// <summary>
        /// Gets the reusable test data property.
        /// </summary>
        public static IEnumerable<object[]> ReusableTestDataProperty2 => [[1, 2, 3], [4, 5, 6]];

        /// <summary>
        /// The reusable test data method.
        /// </summary>
        /// <returns>
        /// The <see cref="IEnumerable"/>.
        /// </returns>
        public static IEnumerable<object[]> ReusableTestDataMethod2() => [[1, 2, 3], [4, 5, 6]];

        /// <summary>
        /// The reusable test data field.
        /// </summary>
        public static IEnumerable<object[]> ReusableTestDataField2 = [[1, 2, 3], [4, 5, 6]];

        /// <summary>
        /// The custom display name method.
        /// </summary>
        /// <param name="methodInfo">
        /// The method info of test method.
        /// </param>
        /// <param name="data">
        /// The test data which is passed to test method.
        /// </param>
        /// <returns>
        /// The <see cref="string"/>.
        /// </returns>
        public static string GetCustomDynamicDataDisplayName2(MethodInfo methodInfo, object[] data)
            => $"DynamicDataTestWithDisplayName {methodInfo.Name} with {data.Length} parameters";
    }

    [TestClass]
    internal class TestClassTupleData
    {
        public static IEnumerable<Tuple<int, string>> GetDataWithTuple()
        {
            yield return new(0, "0");
            yield return new(1, "1");
        }

        public static IEnumerable<Tuple<int, string>> DataWithTuple
        {
            get
            {
                yield return new(0, "0");
                yield return new(1, "1");
            }
        }

        [SuppressMessage("StyleCop.CSharp.ReadabilityRules", "SA1141:Use tuple syntax", Justification = "We want to explicitly test this syntax")]
        public static IEnumerable<ValueTuple<int, string>> GetDataWithValueTuple()
        {
            yield return new(0, "0");
            yield return new(1, "1");
        }

        [SuppressMessage("StyleCop.CSharp.ReadabilityRules", "SA1141:Use tuple syntax", Justification = "We want to explicitly test this syntax")]
        public static IEnumerable<ValueTuple<int, string>> DataWithValueTuple
        {
            get
            {
                yield return new(0, "0");
                yield return new(1, "1");
            }
        }

        public static IEnumerable<(int Integer, string AsString)> GetDataWithValueTupleWithTupleSyntax()
        {
            yield return (0, "0");
            yield return (1, "1");
        }

        public static IEnumerable<(int Integer, string AsString)> DataWithValueTupleWithTupleSyntax
        {
            get
            {
                yield return (0, "0");
                yield return (1, "1");
            }
        }

        [TestMethod]
        public void DynamicDataTestWithTuple(int value, string integerAsString)
        {
        }
    }

    public void GetData_OwnDeclaringTypeArgumentConstructor_PreservesArgumentsAndRejectsWrongArity()
    {
        MethodInfo method = typeof(ArgumentConstructorFixture).GetMethod(nameof(ArgumentConstructorFixture.Consumer))!;
        var attribute = new DynamicDataAttribute(nameof(ArgumentConstructorFixture.Rows), 7, "label");
        object[][] rows = attribute.GetData(method).ToArray();
        rows.Should().HaveCount(2);
        rows[0].Should().Equal(7, "label");
        rows[1].Should().Equal("label", 8);

        var wrongArity = new DynamicDataAttribute(nameof(ArgumentConstructorFixture.Rows), 7);
        Action action = () => wrongArity.GetData(method);
        action.Should().ThrowExactly<TargetParameterCountException>().WithMessage("Parameter count mismatch.");
    }

    private sealed class ArgumentConstructorFixture
    {
        public static IEnumerable<object[]> Rows(int number, string label) => [[number, label], [label, number + 1]];

        public void Consumer(int number, string label)
        {
            _ = number;
            _ = label;
        }
    }

    public void EmptyDataSourceDiagnostic_UsesNamedCapabilityOrGenericFallbackWithoutReadingDataAgain()
    {
        ITestDataSource named = new DynamicDataAttribute(nameof(EmptySourceFixture.Rows), typeof(EmptySourceFixture));
        named.GetData(_testMethodInfo).Should().BeEmpty();
        ArgumentException namedError = named.GetExceptionForEmptyDataSource(_testMethodInfo);
        namedError.Message.Should().Be(
            $"Property or method Rows on {typeof(EmptySourceFixture).FullName} returns empty IEnumerable<object[]>.");
        namedError.ParamName.Should().BeNull();

        var unnamed = new UnnamedEmptySource();
        ArgumentException genericError = unnamed.GetExceptionForEmptyDataSource(_testMethodInfo);
        genericError.Message.Should().Be("Property or method GetData on UnnamedEmptySource returns empty IEnumerable<object[]>.");
        genericError.ParamName.Should().BeNull();
        unnamed.ReadCalls.Should().Be(0);
    }

    private sealed class EmptySourceFixture
    {
        public static IEnumerable<object?[]> Rows => [];
    }

    private sealed class UnnamedEmptySource : ITestDataSource
    {
        public int ReadCalls { get; private set; }

        public IEnumerable<object?[]> GetData(MethodInfo methodInfo)
        {
            ReadCalls++;
            return [];
        }

        public string? GetDisplayName(MethodInfo methodInfo, object?[]? data) => null;
    }
}

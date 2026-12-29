// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Discovery;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Discovery;

public partial class TypeEnumeratorTests
{
    // Overloads share a name, so duplicate detection must key on the full method signature to keep every generated descriptor.
    public void EnumerateShouldKeepOverloadedGeneratedDescriptorsAsDistinctTests()
    {
        Type type = typeof(DescriptorOverloadedTestClass);
        MethodInfo[] methods =
        [
            type.GetMethod(nameof(DescriptorOverloadedTestClass.Overloaded), Type.EmptyTypes)!,
            type.GetMethod(nameof(DescriptorOverloadedTestClass.Overloaded), [typeof(int)])!,
        ];
        SetGeneratedDescriptorOperations(type, methods, areAllTestMethodsSupported: true);
        SetupTestClassAndTestMethods(isValidTestClass: true, isValidTestMethod: false);
        TypeEnumerator typeEnumerator = GetTypeEnumeratorInstance(type, Assembly.GetExecutingAssembly().Location);

        List<MSTest.TestAdapter.ObjectModel.UnitTestElement>? tests = typeEnumerator.Enumerate(_warnings, useGeneratedDescriptors: true);

        tests.Should().HaveCount(2);
        tests.Should().OnlyContain(test => test.IsFromGeneratedDescriptor);
        tests.Select(test => test.TestMethod.MethodInfo).Should().Equal(methods);
        tests.Select(test => test.TestMethod.ParameterTypes).Should().Equal(string.Empty, "System.Int32");
    }

    // Runtime-discovered overloads also share a name, so the reflection path must key duplicates on the full signature too.
    public void EnumerateShouldKeepOverloadedRuntimeMethodsAsDistinctTests()
    {
        Type type = typeof(DescriptorOverloadedTestClass);
        _mockTypeValidator.Setup(tv => tv.IsValidTestClass(It.IsAny<Type>(), It.IsAny<List<string>>())).Returns(true);
        _mockTestMethodValidator
            .Setup(tmv => tmv.IsValidTestMethod(It.IsAny<MethodInfo>(), It.IsAny<Type>(), It.IsAny<ICollection<string>>()))
            .Returns((MethodInfo method, Type _, ICollection<string> _) => method.Name == nameof(DescriptorOverloadedTestClass.Overloaded));
        TypeEnumerator typeEnumerator = GetTypeEnumeratorInstance(type, Assembly.GetExecutingAssembly().Location);

        List<MSTest.TestAdapter.ObjectModel.UnitTestElement>? tests = typeEnumerator.Enumerate(_warnings);

        tests.Should().NotBeNull();
        tests!.Select(test => test.TestMethod.ParameterTypes).Should().BeEquivalentTo([string.Empty, "System.Int32"]);
    }

    // The class-level [ResourceLock] and [DependsOn] attributes are read once per type and reused for every test method.
    public void EnumerateShouldReadClassLevelLocksAndDependenciesOncePerType()
    {
        Type type = typeof(DescriptorOverloadedTestClass);
        _mockTypeValidator.Setup(tv => tv.IsValidTestClass(It.IsAny<Type>(), It.IsAny<List<string>>())).Returns(true);
        _mockTestMethodValidator
            .Setup(tmv => tmv.IsValidTestMethod(It.IsAny<MethodInfo>(), It.IsAny<Type>(), It.IsAny<ICollection<string>>()))
            .Returns((MethodInfo method, Type _, ICollection<string> _) => method.Name == nameof(DescriptorOverloadedTestClass.Overloaded));
        TypeEnumerator typeEnumerator = GetTypeEnumeratorInstance(type, Assembly.GetExecutingAssembly().Location);

        typeEnumerator.Enumerate(_warnings).Should().HaveCount(2);

        _mockReflectHelper.Verify(helper => helper.GetAttributes<ResourceLockAttribute>(type), Times.Once());
        _mockReflectHelper.Verify(helper => helper.GetAttributes<DependsOnAttribute>(type), Times.Once());
    }
}

[TestClass]
public class DescriptorOverloadedTestClass
{
    [TestMethod]
    public void Overloaded()
    {
    }

    [TestMethod]
    public void Overloaded(int value)
    {
    }
}

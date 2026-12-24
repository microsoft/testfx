// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public partial class AssertTests
{
    #region Instance tests
    public void InstanceShouldReturnAnInstanceOfAssert() => Assert.That.Should().NotBeNull();

    public void InstanceShouldCacheAssertInstance() => Assert.That.Should().BeSameAs(Assert.That);
    #endregion

    #region BuildUserMessage tests

    // See https://github.com/dotnet/sdk/issues/25373
    public void BuildUserMessageDoesNotThrowWhenMessageContainsInvalidStringFormatCompositeAndNoArgumentsPassed()
    {
        string message = Assert.BuildUserMessage("{");
        message.Should().Be("{");
    }
    #endregion

    #region Obsolete methods tests
#if DEBUG
    public void ObsoleteEqualsMethodThrowsAssertFailedException()
    {
#pragma warning disable CS0618, MSTEST0100 // Type or member is obsolete
        Action act = () => Assert.Equals("test", "test");
#pragma warning restore CS0618, MSTEST0100 // Type or member is obsolete
        act.Should().Throw<AssertFailedException>()
           .WithMessage("*Assert.Equals should not be used for Assertions*");
    }

    public void ObsoleteReferenceEqualsMethodThrowsAssertFailedException()
    {
        object obj = new();
#pragma warning disable CS0618, MSTEST0101 // Type or member is obsolete
        Action act = () => Assert.ReferenceEquals(obj, obj);
#pragma warning restore CS0618, MSTEST0101 // Type or member is obsolete
        act.Should().Throw<AssertFailedException>()
           .WithMessage("*Assert.ReferenceEquals should not be used for Assertions*");
    }
#endif

    public void ObsoleteEqualsMethodsExposeDiagnosticIdAndHelpLinkOnEveryTargetFramework()
    {
        GetObsoleteDiagnosticMetadata(nameof(object.Equals)).Should().Be(("MSTEST0100", "https://aka.ms/mstest/diagnostics#{0}"));
        GetObsoleteDiagnosticMetadata(nameof(object.ReferenceEquals)).Should().Be(("MSTEST0101", "https://aka.ms/mstest/diagnostics#{0}"));

        static (string? DiagnosticId, string? UrlFormat) GetObsoleteDiagnosticMetadata(string methodName)
        {
            MethodInfo method = typeof(Assert).GetMethod(methodName, BindingFlags.Public | BindingFlags.Static, null, [typeof(object), typeof(object)], null)!;

            // Down-level builds use an internal ObsoleteAttribute shim, so match the attribute by name as compilers do.
            CustomAttributeData obsolete = method.GetCustomAttributesData().Single(a => a.AttributeType.FullName == "System.ObsoleteAttribute");
            return (
                obsolete.NamedArguments.SingleOrDefault(a => a.MemberName == "DiagnosticId").TypedValue.Value as string,
                obsolete.NamedArguments.SingleOrDefault(a => a.MemberName == "UrlFormat").TypedValue.Value as string);
        }
    }
    #endregion

    private static Task<string> GetHelloStringAsync()
        => Task.FromResult("Hello");

    private sealed class DummyClassTrackingToStringCalls
    {
        public bool WasToStringCalled { get; private set; }

        public override string ToString()
        {
            WasToStringCalled = true;
            return nameof(DummyClassTrackingToStringCalls);
        }
    }

    private sealed class DummyIFormattable : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider)
            => "DummyIFormattable.ToString()";
    }

    public void ObsoleteObjectEqualityApis_RejectCallsWithActionableDiagnostic()
    {
        (string Name, string Reason)[] cases =
        [
            ("Equals", "Assert.Equals should not be used for Assertions. Please use Assert.AreEqual & overloads instead."),
            ("ReferenceEquals", "Assert.ReferenceEquals should not be used for Assertions. Please use Assert.AreSame & overloads instead."),
        ];
        object shared = new();
        object?[][] arguments = [[null, null], [shared, shared], [shared, new object()]];
        foreach ((string name, string reason) in cases)
        {
            System.Reflection.MethodInfo method = typeof(Assert).GetMethod(
                name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly)!;
            foreach (object?[] operands in arguments)
            {
                Action action = () => method.Invoke(null, operands);
                Exception? failure = action.Should().ThrowExactly<System.Reflection.TargetInvocationException>().Which.InnerException;
                failure.Should().BeOfType<AssertFailedException>().Which.Message.Replace("\r\n", "\n")
                    .Should().Be($"Assertion failed.\n{reason}");
            }
        }
    }
}

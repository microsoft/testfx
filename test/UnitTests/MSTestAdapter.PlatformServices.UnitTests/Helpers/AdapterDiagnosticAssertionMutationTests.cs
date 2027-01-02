// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if DEBUG && !NETFRAMEWORK
using AwesomeAssertions;

using Microsoft.Testing.TestInfrastructure;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Helpers;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Helpers;

/// <summary>
/// Pins the internal-error diagnostics that the adapter reports through debug assertions.
/// </summary>
public sealed class AdapterDiagnosticAssertionMutationTests : TestContainer
{
    public void GetFormattedExceptionMessage_ReportsAMissingException()
    {
        var assertions = new List<string?>();
        using (new DiagnosticAssertionObserver(assertions.Add))
        {
            try
            {
                _ = ExceptionHelper.GetFormattedExceptionMessage(null!);
            }
            catch (NullReferenceException)
            {
                // The diagnostic is the contract under test; the null exception is not otherwise supported.
            }
        }

        assertions.Should().NotBeEmpty();
        assertions[0].Should().Be("exception should not be null.");
    }

    public void GetFirstAttributeOrDefault_ReportsANonSealedAttributeType()
    {
        var assertions = new List<string?>();
        var marker = new OpenMarkerAttribute();

        OpenMarkerAttribute? found;
        using (new DiagnosticAssertionObserver(assertions.Add))
        {
            found = AttributeQueryHelper.GetFirstAttributeOrDefault<OpenMarkerAttribute>([marker]);
        }

        found.Should().BeSameAs(marker);
        assertions.Should().Equal($"Expected '{typeof(OpenMarkerAttribute)}' to be sealed, but was not.");
    }

    public void GetFirstAttributeOrDefault_ReportsANullEntryAndSkipsIt()
    {
        var assertions = new List<string?>();
        var marker = new SealedMarkerAttribute();

        SealedMarkerAttribute? found;
        using (new DiagnosticAssertionObserver(assertions.Add))
        {
            found = AttributeQueryHelper.GetFirstAttributeOrDefault<SealedMarkerAttribute>([null!, marker]);
        }

        found.Should().BeSameAs(marker);
        assertions.Should().Equal($"AttributeQueryHelper: internal error: null entry in the attributes array while looking for '{typeof(SealedMarkerAttribute)}'.");
    }

    public void IsAttributeDefined_ReportsANullEntryAndSkipsIt()
    {
        var assertions = new List<string?>();

        bool found;
        using (new DiagnosticAssertionObserver(assertions.Add))
        {
            found = AttributeQueryHelper.IsAttributeDefined<SealedMarkerAttribute>([null!, new SealedMarkerAttribute()]);
        }

        found.Should().BeTrue();
        assertions.Should().Equal($"AttributeQueryHelper: internal error: null entry in the attributes array while looking for '{typeof(SealedMarkerAttribute)}'.");
    }

    public void GetSingleAttributeOrDefault_ReportsANullEntryAndSkipsIt()
    {
        var assertions = new List<string?>();
        var marker = new SealedMarkerAttribute();

        SealedMarkerAttribute? found;
        using (new DiagnosticAssertionObserver(assertions.Add))
        {
            found = AttributeQueryHelper.GetSingleAttributeOrDefault<SealedMarkerAttribute>([null!, marker]);
        }

        found.Should().BeSameAs(marker);
        assertions.Should().Equal($"AttributeQueryHelper: internal error: null entry in the attributes array while looking for '{typeof(SealedMarkerAttribute)}'.");
    }

    [AttributeUsage(AttributeTargets.All)]
    public class OpenMarkerAttribute : Attribute;

    [AttributeUsage(AttributeTargets.All)]
    public sealed class SealedMarkerAttribute : Attribute;
}
#endif

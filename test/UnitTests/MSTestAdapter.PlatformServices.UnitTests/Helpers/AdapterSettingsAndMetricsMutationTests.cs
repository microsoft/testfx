// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Xml;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Helpers;

public sealed class AdapterSettingsAndMetricsMutationTests : TestContainer
{
    public void RunSettingsReaderSkipsCommentsAndWhitespace()
    {
        using var reader = XmlReader.Create(new StringReader("<RunSettings>\r\n  <!-- note -->\r\n  <MSTest />\r\n</RunSettings>"), RunSettingsUtilities.ReaderSettings);

        reader.Read().Should().BeTrue();
        reader.Name.Should().Be("RunSettings");
        reader.Read().Should().BeTrue();
        (reader.NodeType, reader.Name).Should().Be((XmlNodeType.Element, "MSTest"), "comments and insignificant whitespace are not surfaced to the settings readers");
    }

#if !WINDOWS_UWP
    public void BuildExecutionMetricsIncludesTheDataDrivenMetrics()
    {
        var collector = new MSTestTelemetryDataCollector();
        collector.TrackDataDrivenTest(3, []);

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.data_driven.tests"].Should().Be(1d);
        metrics["mstest.data_driven.rows_total"].Should().Be(3d);
        metrics["mstest.data_driven.rows_max"].Should().Be(3d);
    }
#endif
}

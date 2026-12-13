// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.OutputDevice;

using Moq;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class ProgressReportingConfigurationTests
{
    [TestMethod]
    [DataRow("1", true)]
    [DataRow("true", true)]
    [DataRow(" TRUE ", true)]
    [DataRow("on", true)]
    [DataRow("enable", true)]
    [DataRow(null, false)]
    [DataRow("", false)]
    [DataRow("   ", false)]
    [DataRow("0", false)]
    [DataRow("false", false)]
    [DataRow("off", false)]
    [DataRow("yes", false)]
    public void IsScrollRegionEnabled_AcceptsOnlyOnValues(string? value, bool expected)
    {
        var environment = new Mock<IEnvironment>();
        environment.Setup(e => e.GetEnvironmentVariable(ProgressReportingConfiguration.MTP_PROGRESS_SCROLL_REGION)).Returns(value);

        Assert.AreEqual(expected, ProgressReportingConfiguration.IsScrollRegionEnabled(environment.Object));
    }

    [TestMethod]
    [DataRow(null, null, 60, DisplayName = "Nothing set uses default")]
    [DataRow(null, "15", 15, DisplayName = "Config used when env var unset")]
    [DataRow(null, "0", 0, DisplayName = "Config 0 disables")]
    [DataRow(null, "-1", 60, DisplayName = "Negative config falls back to default")]
    [DataRow(null, "abc", 60, DisplayName = "Invalid config falls back to default")]
    [DataRow("5", "15", 5, DisplayName = "Env var overrides config")]
    [DataRow("0", "15", 0, DisplayName = "Env var 0 overrides config")]
    [DataRow("abc", "15", 15, DisplayName = "Invalid env var falls back to config")]
    public void GetSlowTestThreshold_ResolvesEnvironmentThenConfigurationThenDefault(string? environmentValue, string? configurationValue, int expectedSeconds)
    {
        Mock<IEnvironment> environment = new();
        environment.Setup(e => e.GetEnvironmentVariable(ProgressReportingConfiguration.MTP_PROGRESS_SLOW_TEST_SECONDS)).Returns(environmentValue);
        Mock<IConfiguration> configuration = new();
        configuration.Setup(c => c["platformOptions:slowTestThresholdSeconds"]).Returns(configurationValue);

        Assert.AreEqual(
            TimeSpan.FromSeconds(expectedSeconds),
            ProgressReportingConfiguration.GetSlowTestThreshold(environment.Object, configuration.Object));
    }

    [TestMethod]
    public void GetSlowTestThreshold_NullConfigurationUsesDefault()
        => Assert.AreEqual(
            TimeSpan.FromSeconds(60),
            ProgressReportingConfiguration.GetSlowTestThreshold(new Mock<IEnvironment>().Object, configuration: null));
}

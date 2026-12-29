// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.Testing.Extensions;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.CommandLine;
using Microsoft.Testing.Platform.Extensions.TestHostControllers;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Services;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Resources;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.TestingPlatformAdapter;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using TestFramework.ForTestingMSTest;

using EnvironmentVariable = Microsoft.Testing.Platform.Extensions.TestHostControllers.EnvironmentVariable;
using IEnvironment = Microsoft.Testing.Platform.Helpers.IEnvironment;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public sealed class MSTestRunSettingsProviderTests : TestContainer
{
    public async Task NativeBuilderUsesRunSettingsResultsDirectory()
    {
        string settingsPath = Path.GetTempFileName();
        string resultsDirectory = Path.ChangeExtension(settingsPath, ".results");
        try
        {
            var runSettings = new XDocument(
                new XElement("RunSettings", new XElement("RunConfiguration", new XElement("ResultsDirectory", resultsDirectory))));
            runSettings.Save(settingsPath);
            ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync([]);
            try
            {
                builder.AddMSTest(() => []);
                var module = new Mock<ITestApplicationModuleInfo>();
                module.Setup(info => info.GetCurrentTestApplicationFullPath()).Returns(settingsPath);
                builder.Configuration.AddConfigurationSource(() => new JsonConfigurationSource(module.Object, Mock.Of<IFileSystem>(), null));
                var settingsOption = new CommandLineParseResult(null, [new("settings", [settingsPath])], []);

                IConfiguration configuration = await ((ConfigurationManager)builder.Configuration).BuildAsync(null, settingsOption);

                configuration[PlatformConfigurationConstants.PlatformResultDirectory].Should().Be(resultsDirectory);
            }
            finally
            {
                await ((IAsyncCleanableExtension)builder).CleanupAsync();
            }
        }
        finally
        {
            File.Delete(settingsPath);
        }
    }

    public async Task ConfigurationBuildLoadsResultsDirectoryAndRejectsOtherKeys()
    {
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.Setup(value => value.ExistFile("chosen.runsettings")).Returns(true);
        fileSystem.Setup(value => value.ReadAllText("chosen.runsettings"))
            .Returns("<RunSettings><RunConfiguration><ResultsDirectory>chosen-results</ResultsDirectory></RunConfiguration></RunSettings>");
        var extension = new MSTestExtension();
        var source = new MSTestRunSettingsConfigurationProvider(extension, fileSystem.Object);

        IConfigurationProvider provider = await source.BuildAsync(new CommandLineParseResult(null, [new("settings", ["chosen.runsettings"])], []));
        await provider.LoadAsync();

        provider.TryGet(PlatformConfigurationConstants.PlatformResultDirectory, out string? result).Should().BeTrue();
        result.Should().Be("chosen-results");
        provider.TryGet("unrelated", out string? unknown).Should().BeFalse();
        unknown.Should().BeNull();
        source.GetChildKeys(null).Should().Equal("platformOptions");
        source.GetChildKeys("platformOptions").Should().Equal("resultDirectory");
        source.GetChildKeys("other").Should().BeEmpty();
        source.Uid.Should().Be("MSTestRunSettingsConfigurationProvider");
        source.Version.Should().Be(extension.Version);
        source.DisplayName.Should().Be("MSTest: runsettings configuration");
        source.Description.Should().Be("Configuration source to bridge VSTest xml runsettings configuration into Microsoft Testing Platform configuration model.");
        (await source.IsEnabledAsync()).Should().BeTrue();
        fileSystem.Verify(value => value.ReadAllText("chosen.runsettings"), Times.Once);
    }

    public async Task ConfigurationWithEmptySettingsDoesNotAdvertiseResultsDirectory()
    {
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.Setup(value => value.ExistFile("empty.runsettings")).Returns(true);
        fileSystem.Setup(value => value.ReadAllText("empty.runsettings")).Returns(string.Empty);
        var source = new MSTestRunSettingsConfigurationProvider(new MSTestExtension(), fileSystem.Object);

        IConfigurationProvider provider = await source.BuildAsync(new CommandLineParseResult(null, [new("settings", ["empty.runsettings"])], []));
        await provider.LoadAsync();

        provider.TryGet(PlatformConfigurationConstants.PlatformResultDirectory, out string? result).Should().BeFalse();
        result.Should().BeNull();
        source.GetChildKeys(null).Should().BeEmpty();
        source.GetChildKeys("platformOptions").Should().BeEmpty();
    }

    public async Task EnvironmentProviderAppliesLockedSecretVariables()
    {
        var environment = new Mock<IEnvironment>();
        environment.Setup(value => value.GetEnvironmentVariable("TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS"))
            .Returns("<RunSettings><RunConfiguration><EnvironmentVariables><FIRST>one=two</FIRST><EMPTY /></EnvironmentVariables></RunConfiguration></RunSettings>");
        var provider = new MSTestRunSettingsEnvironmentVariableProvider(
            new MSTestExtension(), Mock.Of<ICommandLineOptions>(), Mock.Of<IFileSystem>(), environment.Object);
        List<(string Name, string? Value, bool Secret, bool Locked)> updates = [];
        var variables = new Mock<IEnvironmentVariables>(MockBehavior.Strict);
        variables.Setup(value => value.SetVariable(It.IsAny<EnvironmentVariable>()))
            .Callback<EnvironmentVariable>(value => updates.Add((value.Variable, value.Value, value.IsSecret, value.IsLocked)));

        (await provider.IsEnabledAsync()).Should().BeTrue();
        await provider.UpdateAsync(variables.Object);
        (await provider.ValidateTestHostEnvironmentVariablesAsync(variables.Object)).IsValid.Should().BeTrue();

        updates.Should().Equal(("FIRST", "one=two", true, true), ("EMPTY", string.Empty, true, true));
        environment.Verify(value => value.SetEnvironmentVariable(It.IsAny<string>(), It.IsAny<string?>()), Times.Never);
    }

    public async Task EnvironmentProviderWithoutSectionIsDisabled()
    {
        var environment = new Mock<IEnvironment>();
        environment.Setup(value => value.GetEnvironmentVariable("TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS"))
            .Returns("<RunSettings><RunConfiguration /></RunSettings>");
        var provider = new MSTestRunSettingsEnvironmentVariableProvider(
            new MSTestExtension(), Mock.Of<ICommandLineOptions>(), Mock.Of<IFileSystem>(), environment.Object);

        (await provider.IsEnabledAsync()).Should().BeFalse();
        environment.Verify(value => value.SetEnvironmentVariable(It.IsAny<string>(), It.IsAny<string?>()), Times.Never);
    }

    public async Task SettingsOptionRejectsMissingAndUnreadableFiles()
    {
        var fileSystem = new Mock<IFileSystem>();
        var provider = new MSTestRunSettingsCommandLineOptionsProvider(new MSTestExtension(), fileSystem.Object);
        CommandLineOption option = provider.GetCommandLineOptions().Single();
        option.Name.Should().Be("settings");
        option.IsHidden.Should().BeFalse();

        ValidationResult missing = await provider.ValidateOptionArgumentsAsync(option, ["missing.runsettings"]);
        missing.IsValid.Should().BeFalse();
        missing.ErrorMessage.Should().Be(string.Format(CultureInfo.InvariantCulture, PlatformAdapterResources.RunsettingsFileDoesNotExist, "missing.runsettings"));

        fileSystem.Setup(value => value.ExistFile("unreadable.runsettings")).Returns(true);
        fileSystem.Setup(value => value.NewFileStream("unreadable.runsettings", FileMode.Open, FileAccess.Read)).Throws(new UnauthorizedAccessException());
        ValidationResult unreadable = await provider.ValidateOptionArgumentsAsync(option, ["unreadable.runsettings"]);
        unreadable.IsValid.Should().BeFalse();
        unreadable.ErrorMessage.Should().Be(string.Format(CultureInfo.InvariantCulture, PlatformAdapterResources.RunsettingsFileCannotBeRead, "unreadable.runsettings"));
    }

    public async Task SettingsOptionAcceptsReadableFileAndClosesProbe()
    {
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        var file = new Mock<IFileStream>();
        fileSystem.Setup(value => value.ExistFile("readable.runsettings")).Returns(true);
        fileSystem.Setup(value => value.NewFileStream("readable.runsettings", FileMode.Open, FileAccess.Read)).Returns(file.Object);
        var provider = new MSTestRunSettingsCommandLineOptionsProvider(new MSTestExtension(), fileSystem.Object);

        ValidationResult result = await provider.ValidateOptionArgumentsAsync(provider.GetCommandLineOptions().Single(), ["readable.runsettings"]);

        result.IsValid.Should().BeTrue();
        file.Verify(value => value.Dispose(), Times.Once);
    }

    public async Task SettingsOptionDoesNotInspectRunsettingsOutsideBrowser()
    {
        var provider = new MSTestRunSettingsCommandLineOptionsProvider(new MSTestExtension(), Mock.Of<IFileSystem>(MockBehavior.Strict));
        var options = new Mock<ICommandLineOptions>(MockBehavior.Strict);

        (await provider.ValidateCommandLineOptionsAsync(options.Object)).IsValid.Should().BeTrue();

        options.VerifyNoOtherCalls();
    }

    public async Task TestParameterOptionReportsFirstMalformedArgument()
    {
        var provider = new MSTestTestRunParametersCommandLineOptionsProvider(new MSTestExtension());
        CommandLineOption option = provider.GetCommandLineOptions().Should().ContainSingle().Which;
        option.Name.Should().Be("test-parameter");
        option.IsHidden.Should().BeFalse();

        (await provider.ValidateOptionArgumentsAsync(option, ["name=value=with=equals", "empty="])).IsValid.Should().BeTrue();
        ValidationResult invalid = await provider.ValidateOptionArgumentsAsync(option, ["name=value", "first-invalid", "second-invalid"]);
        invalid.IsValid.Should().BeFalse();
        invalid.ErrorMessage.Should().Be(string.Format(CultureInfo.CurrentCulture, PlatformAdapterResources.TestRunParameterOptionArgumentIsNotParameter, "first-invalid"));
    }

    public void TestCaseFilterOptionIsVisible()
    {
        var provider = new MSTestTestCaseFilterCommandLineOptionsProvider(new MSTestExtension());
        CommandLineOption option = provider.GetCommandLineOptions().Should().ContainSingle().Which;
        option.Name.Should().Be("filter");
        option.IsHidden.Should().BeFalse();
    }

    public async Task RunSettingsFileFromCommandLineTakesPrecedenceOverEnvironment()
    {
        var commandLine = new Mock<ICommandLineOptions>(MockBehavior.Strict);
        string[]? paths = ["cli.runsettings"];
        commandLine.Setup(value => value.TryGetOptionArgumentList("settings", out paths)).Returns(true);
        var environment = new Mock<IEnvironment>(MockBehavior.Strict);
        using var content = new MemoryStream(Encoding.UTF8.GetBytes("<RunSettings><RunConfiguration><ResultsDirectory>cli-results</ResultsDirectory></RunConfiguration></RunSettings>"));
        var file = new Mock<IFileStream>();
        file.SetupGet(value => value.Stream).Returns(content);
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.Setup(value => value.ExistFile("cli.runsettings")).Returns(true);
        fileSystem.Setup(value => value.NewFileStream("cli.runsettings", FileMode.Open, FileAccess.Read)).Returns(file.Object);

        XDocument? settings = await RunSettingsProviderHelper.TryLoadRunSettingsAsync(commandLine.Object, fileSystem.Object, environment.Object, "settings");

        (settings?.Root?.Element("RunConfiguration")?.Element("ResultsDirectory")?.Value).Should().Be("cli-results");
        environment.VerifyNoOtherCalls();
        file.Verify(value => value.Dispose(), Times.Once);
    }

    public async Task InlineRunSettingsTakePrecedenceWhenCommandLineFileDoesNotExist()
    {
        var commandLine = new Mock<ICommandLineOptions>(MockBehavior.Strict);
        string[]? paths = ["missing.runsettings"];
        commandLine.Setup(value => value.TryGetOptionArgumentList("settings", out paths)).Returns(true);
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.Setup(value => value.ExistFile("missing.runsettings")).Returns(false);
        var environment = new Mock<IEnvironment>(MockBehavior.Strict);
        environment.Setup(value => value.GetEnvironmentVariable("TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS"))
            .Returns("<RunSettings><RunConfiguration><ResultsDirectory>inline-results</ResultsDirectory></RunConfiguration></RunSettings>");

        XDocument? settings = await RunSettingsProviderHelper.TryLoadRunSettingsAsync(commandLine.Object, fileSystem.Object, environment.Object, "settings");

        (settings?.Root?.Element("RunConfiguration")?.Element("ResultsDirectory")?.Value).Should().Be("inline-results");
        environment.Verify(value => value.GetEnvironmentVariable("TESTINGPLATFORM_VSTESTBRIDGE_RUNSETTINGS_FILE"), Times.Never);
    }

    public async Task RunSettingsFallBackToEnvironmentFileWhenCommandLineAndInlineSettingsAreEmpty()
    {
        var commandLine = new Mock<ICommandLineOptions>(MockBehavior.Strict);
        string[]? paths = [];
        commandLine.Setup(value => value.TryGetOptionArgumentList("settings", out paths)).Returns(true);
        var environment = new Mock<IEnvironment>(MockBehavior.Strict);
        environment.Setup(value => value.GetEnvironmentVariable("TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS")).Returns(string.Empty);
        environment.Setup(value => value.GetEnvironmentVariable("TESTINGPLATFORM_VSTESTBRIDGE_RUNSETTINGS_FILE")).Returns("fallback.runsettings");
        using var content = new MemoryStream(Encoding.UTF8.GetBytes("<RunSettings><RunConfiguration><ResultsDirectory>fallback-results</ResultsDirectory></RunConfiguration></RunSettings>"));
        var file = new Mock<IFileStream>();
        file.SetupGet(value => value.Stream).Returns(content);
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.Setup(value => value.ExistFile("fallback.runsettings")).Returns(true);
        fileSystem.Setup(value => value.NewFileStream("fallback.runsettings", FileMode.Open, FileAccess.Read)).Returns(file.Object);

        XDocument? settings = await RunSettingsProviderHelper.TryLoadRunSettingsAsync(commandLine.Object, fileSystem.Object, environment.Object, "settings");

        (settings?.Root?.Element("RunConfiguration")?.Element("ResultsDirectory")?.Value).Should().Be("fallback-results");
        file.Verify(value => value.Dispose(), Times.Once);
    }

    public async Task RunSettingsDoNotOpenEmptyOrMissingEnvironmentFile()
    {
        var commandLine = new Mock<ICommandLineOptions>(MockBehavior.Strict);
        string[]? paths = null;
        commandLine.Setup(value => value.TryGetOptionArgumentList("settings", out paths)).Returns(false);
        var environment = new Mock<IEnvironment>(MockBehavior.Strict);
        environment.Setup(value => value.GetEnvironmentVariable("TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS")).Returns(string.Empty);
        environment.SetupSequence(value => value.GetEnvironmentVariable("TESTINGPLATFORM_VSTESTBRIDGE_RUNSETTINGS_FILE"))
            .Returns(string.Empty)
            .Returns("missing.runsettings");
        var fileSystem = new Mock<IFileSystem>(MockBehavior.Strict);
        fileSystem.Setup(value => value.ExistFile("missing.runsettings")).Returns(false);

        (await RunSettingsProviderHelper.TryLoadRunSettingsAsync(commandLine.Object, fileSystem.Object, environment.Object, "settings")).Should().BeNull();
        (await RunSettingsProviderHelper.TryLoadRunSettingsAsync(commandLine.Object, fileSystem.Object, environment.Object, "settings")).Should().BeNull();

        fileSystem.Verify(value => value.ExistFile("missing.runsettings"), Times.Once);
        fileSystem.VerifyNoOtherCalls();
    }
}

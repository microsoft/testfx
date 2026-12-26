// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if !WINDOWS_UWP && !WIN_UI
using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Deployment;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Utilities;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Utilities;

using Moq;

using MSTestAdapter.PlatformServices.UnitTests.Utilities;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Services;

public class TestDeploymentTests : TestContainer
{
    private const string DefaultDeploymentItemPath = @"c:\temp";
    private const string DefaultDeploymentItemOutputDirectory = "out";

    private readonly Mock<IReflectionOperations> _mockReflectionOperations;
    private readonly Mock<FileUtility> _mockFileUtility;

#pragma warning disable IDE0044 // Add readonly modifier
    private IList<string> _warnings;
#pragma warning restore IDE0044 // Add readonly modifier

    public TestDeploymentTests()
    {
        _mockReflectionOperations = new Mock<IReflectionOperations>();
        _mockFileUtility = new Mock<FileUtility>();
        _warnings = [];

        // Reset adapter settings.
        MSTestSettingsProvider.Reset();
    }

    #region GetDeploymentItems tests.

    public void GetDeploymentItemsReturnsNullWhenNoDeploymentItems()
    {
        MethodInfo methodInfo = typeof(TestDeploymentTests).GetMethod("GetDeploymentItemsReturnsNullWhenNoDeploymentItems")!;
        new TestDeployment().GetDeploymentItems(methodInfo, typeof(TestDeploymentTests), _warnings).Should().BeNull();
    }

    public void GetDeploymentItemsReturnsDeploymentItems()
    {
        // Arrange.
        var testDeployment = new TestDeployment(new DeploymentItemUtility(_mockReflectionOperations.Object), null!, null!);

        // setup mocks
        KeyValuePair<string, string>[] methodLevelDeploymentItems =
        [
            new KeyValuePair<string, string>(
                DefaultDeploymentItemPath,
                DefaultDeploymentItemOutputDirectory),
        ];
        KeyValuePair<string, string>[] classLevelDeploymentItems =
        [
            new KeyValuePair<string, string>(
                DefaultDeploymentItemPath + "\\temp2",
                DefaultDeploymentItemOutputDirectory),
        ];
        MethodInfo memberInfo = typeof(TestDeploymentTests).GetMethod("GetDeploymentItemsReturnsDeploymentItems")!;
        SetupDeploymentItems(memberInfo, methodLevelDeploymentItems);
        SetupDeploymentItems(typeof(TestDeploymentTests), classLevelDeploymentItems);

        // Act.
        KeyValuePair<string, string>[]? deploymentItems = testDeployment.GetDeploymentItems(memberInfo, typeof(TestDeploymentTests), _warnings);

        // Assert.
        var expectedDeploymentItems = new KeyValuePair<string, string>[]
        {
            new(
                DefaultDeploymentItemPath,
                DefaultDeploymentItemOutputDirectory),
            new(
                DefaultDeploymentItemPath + "\\temp2",
                DefaultDeploymentItemOutputDirectory),
        };

        deploymentItems.Should().BeEquivalentTo(expectedDeploymentItems);
    }

    #endregion

    #region Cleanup tests

    public void CleanupShouldNotDeleteDirectoriesIfRunDirectoriesIsNull()
    {
        var testDeployment = new TestDeployment(null!, null!, _mockFileUtility.Object);

        testDeployment.Cleanup();

        _mockFileUtility.Verify(fu => fu.DeleteDirectories(It.IsAny<string>()), Times.Never);
    }

    public void CleanupShouldNotDeleteDirectoriesIfRunSettingsSpecifiesSo()
    {
        string runSettingsXml =
            "<DeleteDeploymentDirectoryAfterTestRunIsComplete>False</DeleteDeploymentDirectoryAfterTestRunIsComplete>";
        StringReader stringReader = new(runSettingsXml);
        var reader = XmlReader.Create(stringReader, XmlRunSettingsUtilities.ReaderSettings);
        MSTestSettingsProvider mstestSettingsProvider = new();
        mstestSettingsProvider.Load(reader);

        UnitTestElement testCase = GetTestCase(typeof(TestDeploymentTests).Assembly.Location);

        // Setup mocks.
        TestDeployment testDeployment = CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories);

        testDeployment.Deploy(new List<UnitTestElement> { testCase }, new DeploymentContext(testRunDirectories.RootDeploymentDirectory, null), new Mock<IAdapterMessageLogger>().Object).Should().BeTrue();

        testDeployment.Cleanup();

        _mockFileUtility.Verify(fu => fu.DeleteDirectories(It.IsAny<string>()), Times.Never);
    }

    public void CleanupShouldDeleteRootDeploymentDirectory()
    {
        UnitTestElement testCase = GetTestCase(typeof(DeploymentUtilityTests).Assembly.Location);

        // Setup mocks.
        TestDeployment testDeployment = CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories);

        testDeployment.Deploy(new List<UnitTestElement> { testCase }, new DeploymentContext(testRunDirectories.RootDeploymentDirectory, null), new Mock<IAdapterMessageLogger>().Object).Should().BeTrue();

        // Act.
        testDeployment.Cleanup();

        _mockFileUtility.Verify(fu => fu.DeleteDirectories(testRunDirectories.RootDeploymentDirectory), Times.Once);
    }

    #endregion

    #region GetDeploymentDirectory tests

    public void GetDeploymentDirectoryShouldReturnNullIfDeploymentDirectoryIsNull() => new TestDeployment().GetDeploymentDirectory().Should().BeNull();

    public void GetDeploymentDirectoryShouldReturnDeploymentOutputDirectory()
    {
        UnitTestElement testCase = GetTestCase(typeof(TestDeploymentTests).Assembly.Location);

        // Setup mocks.
        TestDeployment testDeployment = CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories);

        testDeployment.Deploy(new List<UnitTestElement> { testCase }, new DeploymentContext(testRunDirectories.RootDeploymentDirectory, null), new Mock<IAdapterMessageLogger>().Object).Should().BeTrue();

        // Act.
        testDeployment.GetDeploymentDirectory().Should().Be(testRunDirectories.OutDirectory);
    }

    #endregion

    #region Deploy tests

    public void DeployShouldReturnFalseWhenDeploymentEnabledSetToFalseButHasDeploymentItems()
    {
        UnitTestElement testCase = CreateTestElement("path/to/asm.dll");
        KeyValuePair<string, string>[] kvpArray =
        [
            new KeyValuePair<string, string>(
                DefaultDeploymentItemPath,
                DefaultDeploymentItemOutputDirectory),
        ];
        testCase.DeploymentItems = kvpArray;

        var testDeployment = new TestDeployment(
            new DeploymentItemUtility(_mockReflectionOperations.Object),
            new DeploymentUtility(),
            _mockFileUtility.Object);

        string runSettingsXml =
             "<DeploymentEnabled>False</DeploymentEnabled>";
        StringReader stringReader = new(runSettingsXml);
        var reader = XmlReader.Create(stringReader, XmlRunSettingsUtilities.ReaderSettings);
        MSTestSettingsProvider mstestSettingsProvider = new();
        mstestSettingsProvider.Load(reader);

        // Deployment should not happen
        testDeployment.Deploy(new List<UnitTestElement> { testCase }, new DeploymentContext(null, null), new Mock<IAdapterMessageLogger>().Object).Should().BeFalse();

        // Deployment directories should not be created
        testDeployment.GetDeploymentDirectory().Should().BeNull();
    }

    public void DeployShouldReturnFalseWhenDeploymentEnabledSetToFalseAndHasNoDeploymentItems()
    {
        UnitTestElement testCase = CreateTestElement("path/to/asm.dll");
        testCase.DeploymentItems = null;
        var testDeployment = new TestDeployment(
            new DeploymentItemUtility(_mockReflectionOperations.Object),
            new DeploymentUtility(),
            _mockFileUtility.Object);

        string runSettingsXml =
            "<DeploymentEnabled>False</DeploymentEnabled>";
        StringReader stringReader = new(runSettingsXml);
        var reader = XmlReader.Create(stringReader, XmlRunSettingsUtilities.ReaderSettings);
        MSTestSettingsProvider mstestSettingsProvider = new();
        mstestSettingsProvider.Load(reader);

        // Deployment should not happen
        testDeployment.Deploy(new List<UnitTestElement> { testCase }, new DeploymentContext(null, null), new Mock<IAdapterMessageLogger>().Object).Should().BeFalse();

        // Deployment directories should get created on .NET Framework for compat, but not on .NET Core
#if NETFRAMEWORK
        testDeployment.GetDeploymentDirectory().Should().NotBeNull();
#else
        testDeployment.GetDeploymentDirectory().Should().BeNull();
#endif
    }

    public void DeployShouldReturnFalseWhenDeploymentEnabledSetToTrueButHasNoDeploymentItems()
    {
        UnitTestElement testCase = CreateTestElement("path/to/asm.dll");
        testCase.DeploymentItems = null;
        TestDeployment testDeployment = CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories);

        const string runSettingsXml = "<DeploymentEnabled>True</DeploymentEnabled>";
        using StringReader stringReader = new(runSettingsXml);
        using var reader = XmlReader.Create(stringReader, XmlRunSettingsUtilities.ReaderSettings);
        MSTestSettingsProvider mstestSettingsProvider = new();
        mstestSettingsProvider.Load(reader);

        try
        {
            // Deployment should not happen.
            testDeployment.Deploy(
                new List<UnitTestElement> { testCase },
                new DeploymentContext(testRunDirectories.RootDeploymentDirectory, null),
                new Mock<IAdapterMessageLogger>().Object).Should().BeFalse();

            // Deployment is not performed, but run directories are created by default.
            testDeployment.GetDeploymentDirectory().Should().NotBeNull();
        }
        finally
        {
            TestDeployment.Reset();
            MSTestSettingsProvider.Reset();
        }
    }

    public void DeployShouldNotCreateDirectoriesWhenConfiguredOffForNoDeploymentItems()
    {
        UnitTestElement testCase = CreateTestElement("path/to/asm.dll");
        testCase.DeploymentItems = null;
        var testDeployment = new TestDeployment(
            new DeploymentItemUtility(_mockReflectionOperations.Object),
            new DeploymentUtility(),
            _mockFileUtility.Object);

        string runSettingsXml =
            "<CreateDeploymentDirectoriesWithoutDeploymentItems>False</CreateDeploymentDirectoriesWithoutDeploymentItems>";
        using StringReader stringReader = new(runSettingsXml);
        using var reader = XmlReader.Create(stringReader, XmlRunSettingsUtilities.ReaderSettings);
        MSTestSettingsProvider mstestSettingsProvider = new();
        mstestSettingsProvider.Load(reader);

        string testResultsDirectory = Path.Combine(Path.GetTempPath(), $"MSTest-{Guid.NewGuid():N}");
        try
        {
            // Deployment should not happen.
            testDeployment.Deploy(
                new List<UnitTestElement> { testCase },
                new DeploymentContext(testResultsDirectory, null),
                new Mock<IAdapterMessageLogger>().Object).Should().BeFalse();

#if NETFRAMEWORK
            // .NET Framework keeps creating run directories regardless of the opt-out.
            testDeployment.GetDeploymentDirectory().Should().NotBeNull();
#else
            testDeployment.GetDeploymentDirectory().Should().BeNull();
#endif
        }
        finally
        {
            TestDeployment.Reset();
            MSTestSettingsProvider.Reset();
            if (Directory.Exists(testResultsDirectory))
            {
                Directory.Delete(testResultsDirectory, recursive: true);
            }
        }
    }

    public void DeployShouldReturnTrueWhenDeploymentEnabledSetToTrueAndHasDeploymentItems()
    {
        string source = typeof(TestDeploymentTests).Assembly.Location;
        string deploymentItem = Path.Combine(Path.GetDirectoryName(source)!, "deployment.txt");
        UnitTestElement testCase = CreateTestElement(source);
        testCase.DeploymentItems =
        [
            new KeyValuePair<string, string>(deploymentItem, DefaultDeploymentItemOutputDirectory),
        ];

        TestDeployment testDeployment = CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories);
        string destination = Path.Combine(testRunDirectories.OutDirectory, DefaultDeploymentItemOutputDirectory, Path.GetFileName(deploymentItem));
        _mockFileUtility.Setup(fu => fu.DoesDirectoryExist(deploymentItem)).Returns(false);
        _mockFileUtility.Setup(fu => fu.CopyFileOverwrite(deploymentItem, destination, out It.Ref<string?>.IsAny)).Returns(destination);

        const string runSettingsXml =
            "<DeploymentEnabled>True</DeploymentEnabled>";
        using StringReader stringReader = new(runSettingsXml);
        using var reader = XmlReader.Create(stringReader, XmlRunSettingsUtilities.ReaderSettings);
        MSTestSettingsProvider mstestSettingsProvider = new();
        mstestSettingsProvider.Load(reader);

        try
        {
            testDeployment.Deploy(new List<UnitTestElement> { testCase }, new DeploymentContext(testRunDirectories.RootDeploymentDirectory, null), new Mock<IAdapterMessageLogger>().Object).Should().BeTrue();

            testDeployment.GetDeploymentDirectory().Should().Be(testRunDirectories.OutDirectory);
            _mockFileUtility.Verify(fu => fu.CopyFileOverwrite(deploymentItem, destination, out It.Ref<string?>.IsAny), Times.Once);
        }
        finally
        {
            TestDeployment.Reset();
            MSTestSettingsProvider.Reset();
        }
    }

    #endregion

    #region GetDeploymentInformation tests

#if !NETFRAMEWORK
    public void GetDeploymentInformationWithoutDeploymentItemsUsesEachSourceDirectory()
    {
        string firstDirectory = Path.Combine(Path.GetTempPath(), "first-source");
        string secondDirectory = Path.Combine(Path.GetTempPath(), "second-source");
        string firstSource = Path.Combine(firstDirectory, "first.dll");
        string secondSource = Path.Combine(secondDirectory, "second.dll");
        UnitTestElement firstTest = CreateTestElement(firstSource);
        UnitTestElement secondTest = CreateTestElement(secondSource);
        TestDeployment testDeployment = CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories);

        try
        {
            testDeployment.Deploy(
                [firstTest, secondTest],
                new DeploymentContext(testRunDirectories.RootDeploymentDirectory, null),
                new Mock<IAdapterMessageLogger>().Object).Should().BeFalse();

            IDictionary<string, object> firstProperties = TestDeployment.GetDeploymentInformation(firstSource);
            IDictionary<string, object> secondProperties = TestDeployment.GetDeploymentInformation(secondSource);
            firstProperties[TestContext.DeploymentDirectoryLabel].Should().Be(firstDirectory);
            secondProperties[TestContext.DeploymentDirectoryLabel].Should().Be(secondDirectory);
            firstProperties[TestContext.TestResultsDirectoryLabel].Should().Be(testRunDirectories.InDirectory);
            secondProperties[TestContext.TestResultsDirectoryLabel].Should().Be(testRunDirectories.InDirectory);
        }
        finally
        {
            TestDeployment.Reset();
            MSTestSettingsProvider.Reset();
        }
    }

    public void GetDeploymentInformationAfterDeploymentItemsUsesDeploymentDirectory()
    {
        string firstSource = Path.Combine(Path.GetTempPath(), "first-source", "first.dll");
        string secondSource = Path.Combine(Path.GetTempPath(), "second-source", "second.dll");
        TestDeployment testDeployment = CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories);
        var deploymentContext = new DeploymentContext(testRunDirectories.RootDeploymentDirectory, null);
        IAdapterMessageLogger logger = new Mock<IAdapterMessageLogger>().Object;

        try
        {
            testDeployment.Deploy([CreateTestElement(firstSource)], deploymentContext, logger).Should().BeFalse();
            testDeployment.Deploy([GetTestCase(firstSource)], deploymentContext, logger).Should().BeTrue();

            IDictionary<string, object> properties = TestDeployment.GetDeploymentInformation(secondSource);
            properties[TestContext.DeploymentDirectoryLabel].Should().Be(Path.GetDirectoryName(firstSource));
        }
        finally
        {
            TestDeployment.Reset();
            MSTestSettingsProvider.Reset();
        }
    }

    public void GetDeploymentInformationAfterDeploymentUsesTheOutputDirectoryInsteadOfTheSourceDirectory()
    {
        TestDeployment.Reset();
        MSTestSettingsProvider.Reset();
        string source = typeof(TestDeploymentTests).Assembly.Location;
        string unrelatedSource = Path.Combine(Path.GetTempPath(), "distinct-source", "test.dll");
        string deploymentItem = Path.Combine(Path.GetDirectoryName(typeof(TestDeploymentTests).Assembly.Location)!, "deployment.txt");
        UnitTestElement testCase = CreateTestElement(source);
        testCase.DeploymentItems = [new KeyValuePair<string, string>(deploymentItem, DefaultDeploymentItemOutputDirectory)];
        TestDeployment testDeployment = CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories);
        string destination = Path.Combine(testRunDirectories.OutDirectory, DefaultDeploymentItemOutputDirectory, Path.GetFileName(deploymentItem));
        _mockFileUtility.Setup(fu => fu.DoesDirectoryExist(deploymentItem)).Returns(false);
        _mockFileUtility.Setup(fu => fu.CopyFileOverwrite(deploymentItem, destination, out It.Ref<string?>.IsAny)).Returns(destination);
        using StringReader stringReader = new("<DeploymentEnabled>True</DeploymentEnabled>");
        using var reader = XmlReader.Create(stringReader, XmlRunSettingsUtilities.ReaderSettings);
        MSTestSettingsProvider mstestSettingsProvider = new();
        mstestSettingsProvider.Load(reader);

        try
        {
            testDeployment.Deploy(
                [testCase],
                new DeploymentContext(testRunDirectories.RootDeploymentDirectory, null),
                new Mock<IAdapterMessageLogger>().Object).Should().BeTrue();

            TestDeployment.DeploymentDirectoriesCreatedWithoutDeploymentItems.Should().BeFalse();
            IDictionary<string, object> properties = TestDeployment.GetDeploymentInformation(unrelatedSource);
            properties[TestContext.DeploymentDirectoryLabel].Should().Be(testRunDirectories.OutDirectory);
            testRunDirectories.OutDirectory.Should().NotBe(Path.GetDirectoryName(unrelatedSource));
        }
        finally
        {
            TestDeployment.Reset();
            MSTestSettingsProvider.Reset();
        }
    }
#endif

    public void GetDeploymentInformationShouldReturnAppBaseDirectoryIfRunDirectoryIsNull()
    {
        TestDeployment.Reset();
        IDictionary<string, object> properties = TestDeployment.GetDeploymentInformation(typeof(TestDeploymentTests).Assembly.Location);

        string applicationBaseDirectory = Path.GetDirectoryName(typeof(TestDeploymentTests).Assembly.Location)!;
        var expectedProperties = new Dictionary<string, object>
        {
            [TestContext.TestRunDirectoryLabel] = applicationBaseDirectory,
            [TestContext.DeploymentDirectoryLabel] = applicationBaseDirectory,
            [TestContext.ResultsDirectoryLabel] = applicationBaseDirectory,
            [TestContext.TestRunResultsDirectoryLabel] = applicationBaseDirectory,
            [TestContext.TestResultsDirectoryLabel] = applicationBaseDirectory,
        };
        properties.Should().NotBeNull();
        properties.Should().BeEquivalentTo(expectedProperties);
    }

    public void GetDeploymentInformationShouldReturnRunDirectoryInformationIfSourceIsNull()
    {
        // Arrange.
        UnitTestElement testCase = GetTestCase(typeof(TestDeploymentTests).Assembly.Location);

        // Setup mocks.
        TestDeployment testDeployment = CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories);

        testDeployment.Deploy(new List<UnitTestElement> { testCase }, new DeploymentContext(testRunDirectories.RootDeploymentDirectory, null), new Mock<IAdapterMessageLogger>().Object).Should().BeTrue();

        // Act.
        IDictionary<string, object> properties = TestDeployment.GetDeploymentInformation(null);

        // Assert.
        var expectedProperties = new Dictionary<string, object>
        {
            [TestContext.TestRunDirectoryLabel] = testRunDirectories.RootDeploymentDirectory,
            [TestContext.DeploymentDirectoryLabel] = testRunDirectories.OutDirectory,
            [TestContext.ResultsDirectoryLabel] = testRunDirectories.InDirectory,
            [TestContext.TestRunResultsDirectoryLabel] = testRunDirectories.InMachineNameDirectory,
            [TestContext.TestResultsDirectoryLabel] = testRunDirectories.InDirectory,
        };

        properties.Should().NotBeNull();
        properties.Should().BeEquivalentTo(expectedProperties);
    }

    public void GetDeploymentInformationShouldReturnRunDirectoryInformationIfSourceIsNotNull()
    {
        // Arrange.
        UnitTestElement testCase = GetTestCase(typeof(TestDeploymentTests).Assembly.Location);

        // Setup mocks.
        TestDeployment testDeployment = CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories);

        testDeployment.Deploy(new List<UnitTestElement> { testCase }, new DeploymentContext(testRunDirectories.RootDeploymentDirectory, null), new Mock<IAdapterMessageLogger>().Object).Should().BeTrue();

        // Act.
        IDictionary<string, object> properties = TestDeployment.GetDeploymentInformation(typeof(TestDeploymentTests).Assembly.Location);

        // Assert.
        var expectedProperties = new Dictionary<string, object>
        {
            [TestContext.TestRunDirectoryLabel] = testRunDirectories.RootDeploymentDirectory,
            [TestContext.DeploymentDirectoryLabel] = testRunDirectories.OutDirectory,
            [TestContext.ResultsDirectoryLabel] = testRunDirectories.InDirectory,
            [TestContext.TestRunResultsDirectoryLabel] = testRunDirectories.InMachineNameDirectory,
            [TestContext.TestResultsDirectoryLabel] = testRunDirectories.InDirectory,
        };

        properties.Should().NotBeNull();
        properties.Should().BeEquivalentTo(expectedProperties);
    }

    #endregion

    #region private methods

    private void SetupDeploymentItems(ICustomAttributeProvider attributeProvider, KeyValuePair<string, string>[] deploymentItems)
    {
        var deploymentItemAttributes = new List<DeploymentItemAttribute>();

        foreach (KeyValuePair<string, string> deploymentItem in deploymentItems)
        {
            deploymentItemAttributes.Add(new DeploymentItemAttribute(deploymentItem.Key, deploymentItem.Value));
        }

        _mockReflectionOperations.Setup(
            ru => ru.GetAttributes<DeploymentItemAttribute>(attributeProvider)).Returns(deploymentItemAttributes);
    }

    private static UnitTestElement GetTestCase(string source)
    {
        UnitTestElement testCase = CreateTestElement(source);
        KeyValuePair<string, string>[] kvpArray =
        [
            new KeyValuePair<string, string>(
                DefaultDeploymentItemPath,
                DefaultDeploymentItemOutputDirectory),
        ];
        testCase.DeploymentItems = kvpArray;

        return testCase;
    }

    private static UnitTestElement CreateTestElement(string source)
        => new(new TestMethod("M", "C", source, displayName: null));

    private TestDeployment CreateAndSetupDeploymentRelatedUtilities(out TestRunDirectories testRunDirectories)
    {
        string currentExecutingFolder = Path.GetDirectoryName(typeof(TestDeploymentTests).Assembly.Location)!;

        const bool isAppDomainCreationDisabled =
#if NETFRAMEWORK
            false;
#else
            true;
#endif

        testRunDirectories = new TestRunDirectories(currentExecutingFolder, Path.Combine(currentExecutingFolder, "asm.dll"), isAppDomainCreationDisabled);

        _mockFileUtility.Setup(fu => fu.DoesDirectoryExist(It.Is<string>(s => !s.EndsWith(".dll")))).Returns(true);
        _mockFileUtility.Setup(fu => fu.DoesFileExist(It.IsAny<string>())).Returns(true);
        var mockAssemblyUtility = new Mock<AssemblyUtility>();
#if NETFRAMEWORK
        mockAssemblyUtility.Setup(
           au => au.GetFullPathToDependentAssemblies(It.IsAny<string>(), It.IsAny<string>(), out _warnings))
           .Returns(Array.Empty<string>());
        mockAssemblyUtility.Setup(
            au => au.GetSatelliteAssemblies(It.IsAny<string>()))
            .Returns([]);
#endif
        _mockFileUtility.Setup(fu => fu.GetNextIterationDirectoryName(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(testRunDirectories.RootDeploymentDirectory);

        var deploymentItemUtility = new DeploymentItemUtility(_mockReflectionOperations.Object);

        return new TestDeployment(
            deploymentItemUtility,
            new DeploymentUtility(deploymentItemUtility, mockAssemblyUtility.Object, _mockFileUtility.Object),
            _mockFileUtility.Object);
    }
    #endregion
}
#endif

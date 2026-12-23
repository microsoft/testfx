// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.VSTestBridge.ObjectModel;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Requests;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;

using Moq;

namespace Microsoft.Testing.Extensions.VSTestBridge.UnitTests.ObjectModel;

[TestClass]
public sealed class DiscoveryContextAdapterTests
{
    [TestMethod]
    public void BaseConstructor_DefaultUidMode_MatchesGuidByTestCaseId()
    {
        var id = new Guid("ddb9f729-6838-47d2-8a77-85d14617aec7");
        var settings = new Mock<IRunSettings>();
        settings.SetupGet(value => value.SettingsXml).Returns("<RunSettings />");
        var context = new DefaultContextAdapter(Mock.Of<ICommandLineOptions>(), settings.Object, new TestNodeUidListFilter([new TestNodeUid(id.ToString())]));
        var selectedCase = new TestCase("Suite.Selected", new Uri("executor://bridge"), "tests.dll") { Id = id };
        var unselectedCase = new TestCase(id.ToString(), new Uri("executor://bridge"), "tests.dll");

        ITestCaseFilterExpression? expression = context.GetTestCaseFilter(null, _ => null);

        Assert.IsNotNull(expression);
        Assert.IsTrue(expression.MatchTestCase(selectedCase, property => GetProperty(selectedCase, property)));
        Assert.IsFalse(expression.MatchTestCase(unselectedCase, property => GetProperty(unselectedCase, property)));

        static string? GetProperty(TestCase test, string property) => property switch
        {
            "Id" => test.Id.ToString(),
            "FullyQualifiedName" => test.FullyQualifiedName,
            _ => null,
        };
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Constructor_ComposesSettingsCommandLineAndUidFilters(bool explicitUidMode)
    {
        var options = new Mock<ICommandLineOptions>();
        string[]? arguments = ["Name=Selected"];
        options.Setup(value => value.TryGetOptionArgumentList("filter", out arguments)).Returns(true);
        var settings = new Mock<IRunSettings>();
        settings.SetupGet(value => value.SettingsXml).Returns(
            "<RunSettings><RunConfiguration><TestCaseFilter>Category=Fast</TestCaseFilter></RunConfiguration></RunSettings>");
        var filter = new TestNodeUidListFilter([new TestNodeUid("Suite.Selected")]);
        DiscoveryContextAdapter context = explicitUidMode
            ? new(options.Object, settings.Object, filter, useFullyQualifiedNameAsUid: true)
            : new(options.Object, settings.Object, filter);

        ITestCaseFilterExpression? expression = context.GetTestCaseFilter(null, _ => null);

        Assert.AreSame(settings.Object, context.RunSettings);
        Assert.IsNotNull(expression);
        Assert.AreEqual("(Category=Fast) & (Name=Selected) & (FullyQualifiedName=Suite.Selected)", expression.TestCaseFilterValue);
        var test = new TestCase("Suite.Selected", new Uri("executor://bridge"), "tests.dll");
        Assert.IsTrue(expression.MatchTestCase(test, key => key switch
        {
            "Category" => "Fast",
            "Name" => "Selected",
            "FullyQualifiedName" => "Suite.Selected",
            _ => null,
        }));
        Assert.IsFalse(expression.MatchTestCase(test, key => key switch
        {
            "Category" => "Slow",
            "Name" => "Selected",
            "FullyQualifiedName" => "Suite.Selected",
            _ => null,
        }));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void GetTestCaseFilter_GuidShapedUidMatchesOnlyTheSelectedIdentity(bool useFullyQualifiedNameAsUid)
    {
        const string uid = "f0718900-f19b-4676-9da2-895df5b6d105";
        var settings = new Mock<IRunSettings>();
        settings.SetupGet(value => value.SettingsXml).Returns("<RunSettings />");
        var filter = new TestNodeUidListFilter([new TestNodeUid(uid)]);
        ICommandLineOptions options = Mock.Of<ICommandLineOptions>();
        DiscoveryContextAdapter context = useFullyQualifiedNameAsUid
            ? new(options, settings.Object, filter, useFullyQualifiedNameAsUid: true)
            : new(options, settings.Object, filter);
        Uri executor = new("executor://bridge");
        var byId = new TestCase("Suite.Other", executor, "tests.dll") { Id = new Guid(uid) };
        var byName = new TestCase(uid, executor, "tests.dll") { Id = Guid.Empty };

        ITestCaseFilterExpression? expression = context.GetTestCaseFilter(null, _ => null);

        Assert.IsNotNull(expression);
        Assert.AreEqual(useFullyQualifiedNameAsUid ? $"(FullyQualifiedName={uid})" : $"(Id={uid})", expression.TestCaseFilterValue);
        Assert.AreEqual(!useFullyQualifiedNameAsUid, expression.MatchTestCase(byId, key => GetProperty(byId, key)));
        Assert.AreEqual(useFullyQualifiedNameAsUid, expression.MatchTestCase(byName, key => GetProperty(byName, key)));

        static string? GetProperty(TestCase test, string key) => key switch
        {
            "Id" => test.Id.ToString(),
            "FullyQualifiedName" => test.FullyQualifiedName,
            _ => null,
        };
    }

    [TestMethod]
    public void GetTestCaseFilter_InvalidCommandLineExpressionThrowsInsteadOfReturningAFilter()
    {
        var settings = new Mock<IRunSettings>();
        settings.SetupGet(value => value.SettingsXml).Returns("<RunSettings />");
        var options = new Mock<ICommandLineOptions>();
        string[]? arguments = ["FullyQualifiedName=Example&"];
        options.Setup(value => value.TryGetOptionArgumentList("filter", out arguments)).Returns(true);
        var context = new DiscoveryContextAdapter(options.Object, settings.Object, new NopFilter());

        Assert.ThrowsExactly<TestPlatformFormatException>(() => context.GetTestCaseFilter(null, _ => null));
    }

    private sealed class DefaultContextAdapter(ICommandLineOptions options, IRunSettings settings, ITestExecutionFilter filter)
        : ContextAdapterBase(options, settings, filter);
}

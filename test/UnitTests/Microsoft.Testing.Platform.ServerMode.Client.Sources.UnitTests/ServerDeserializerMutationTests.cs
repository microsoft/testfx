// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias serverclient;

using System.Collections;
using System.Reflection;

using TestFileLocationProperty = serverclient::Microsoft.Testing.Platform.Extensions.Messages.TestFileLocationProperty;
using TestNode = serverclient::Microsoft.Testing.Platform.Extensions.Messages.TestNode;

namespace Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests;

// Client registration replaces server request decoders. Isolate the temporary server table from all
// formatter readers in this assembly, including clients constructed indirectly by other tests.
[TestClass]
[DoNotParallelize]
public sealed class ServerDeserializerMutationTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ServerDecoder_UnknownMethods_PreserveEnvelopeIdentityAndObjectParams(bool request)
        => WithServerDecoders(() =>
        {
            var parameters = new Dictionary<string, object?> { ["detail"] = "value" };
            Dictionary<string, object?> fields = Envelope("custom/method", parameters);
            if (request)
            {
                fields["id"] = "17";
            }

            RpcMessage decoded = SerializerUtilities.Deserialize<RpcMessage>(fields);
            if (request)
            {
                RequestMessage message = Assert.IsInstanceOfType<RequestMessage>(decoded);
                Assert.AreEqual(17, message.Id);
                Assert.AreEqual("17", message.StringId);
                Assert.AreEqual("custom/method", message.Method);
                Assert.AreSame(parameters, message.Params);
            }
            else
            {
                NotificationMessage message = Assert.IsInstanceOfType<NotificationMessage>(decoded);
                Assert.AreEqual("custom/method", message.Method);
                Assert.AreSame(parameters, message.Params);
            }

            fields["params"] = 42;
            fields.Remove("id");
            Assert.IsNull(Assert.IsInstanceOfType<NotificationMessage>(
                SerializerUtilities.Deserialize<RpcMessage>(fields)).Params);
        });

    [TestMethod]
    public void ServerDecoder_ExitWithoutParams_ProducesTypedNotification()
        => WithServerDecoders(() =>
        {
            var fields = new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["method"] = "exit" };
            NotificationMessage message = Assert.IsInstanceOfType<NotificationMessage>(
                SerializerUtilities.Deserialize<RpcMessage>(fields));

            Assert.AreEqual("exit", message.Method);
            Assert.IsInstanceOfType<ExitRequestArgs>(message.Params);
        });

    [TestMethod]
    [DataRow("initialize", false)]
    [DataRow("initialize", true)]
    [DataRow("testing/discoverTests", false)]
    [DataRow("testing/discoverTests", true)]
    [DataRow("testing/runTests", false)]
    [DataRow("testing/runTests", true)]
    [DataRow("$/cancelRequest", false)]
    [DataRow("$/cancelRequest", true)]
    public void ServerDecoder_RequiredParamsMissingOrScalar_PreservesRequestAndReportsInvalidParams(string method, bool scalar)
        => WithServerDecoders(() =>
        {
            var fields = new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["method"] = method, ["id"] = 17 };
            if (scalar)
            {
                fields["params"] = 42;
            }

            RequestMessage message = Assert.IsInstanceOfType<RequestMessage>(
                SerializerUtilities.Deserialize<RpcMessage>(fields));

            Assert.AreEqual(17, message.Id);
            Assert.AreEqual(method, message.Method);
            InvalidRequestParamsArgs invalid = Assert.IsInstanceOfType<InvalidRequestParamsArgs>(message.Params);
            Assert.AreEqual(-32602, invalid.ErrorCode);
            Assert.AreEqual(
                scalar ? "'params' field has wrong type (expected Object)" : "'params' field is missing",
                invalid.ErrorMessage);
        });

    [TestMethod]
    [DataRow("initialize")]
    [DataRow("testing/discoverTests")]
    [DataRow("testing/runTests")]
    [DataRow("$/cancelRequest")]
    public void ServerDecoder_MalformedTypedParams_PreservesIdAndCapturesTheFailure(string method)
        => WithServerDecoders(() =>
        {
            Dictionary<string, object?> fields = Envelope(method, new Dictionary<string, object?>());
            fields["id"] = "17";
            RequestMessage message = Assert.IsInstanceOfType<RequestMessage>(
                SerializerUtilities.Deserialize<RpcMessage>(fields));

            Assert.AreEqual(17, message.Id);
            Assert.AreEqual("17", message.StringId);
            InvalidRequestParamsArgs invalid = Assert.IsInstanceOfType<InvalidRequestParamsArgs>(message.Params);
            Assert.AreEqual(-32602, invalid.ErrorCode);
            Assert.AreEqual(
                method switch
                {
                    "initialize" => "'processId' field is missing",
                    "$/cancelRequest" => "id field should be a string or an int",
                    _ => "'runId' field is missing",
                },
                invalid.ErrorMessage);
        });

    [TestMethod]
    public void ServerDecoder_ValidTypedParams_ProduceTheMatchingRequestArguments()
        => WithServerDecoders(() =>
        {
            Dictionary<string, object?> initialize = Envelope("initialize", InitializeFields());
            initialize["id"] = 17;
            InitializeRequestArgs arguments = Assert.IsInstanceOfType<InitializeRequestArgs>(
                Assert.IsInstanceOfType<RequestMessage>(SerializerUtilities.Deserialize<RpcMessage>(initialize)).Params);
            Assert.AreEqual(42, arguments.ProcessId);
            Assert.AreEqual(new ClientInfo("client", "4.3"), arguments.ClientInfo);

            Dictionary<string, object?> cancel = Envelope("$/cancelRequest", new Dictionary<string, object?> { ["id"] = "23" });
            cancel["id"] = 18;
            CancelRequestArgs cancellation = Assert.IsInstanceOfType<CancelRequestArgs>(
                Assert.IsInstanceOfType<RequestMessage>(SerializerUtilities.Deserialize<RpcMessage>(cancel)).Params);
            Assert.AreEqual(23, cancellation.CancelRequestId);
            Assert.AreEqual("23", cancellation.StringId);
        });

    [TestMethod]
    public void ServerDecoder_Response_PreservesResultIdentityAndStringId()
        => WithServerDecoders(() =>
        {
            var result = new Dictionary<string, object?> { ["answer"] = 42 };
            var fields = new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = "17", ["result"] = result };
            ResponseMessage response = Assert.IsInstanceOfType<ResponseMessage>(SerializerUtilities.Deserialize<RpcMessage>(fields));

            Assert.AreEqual(17, response.Id);
            Assert.AreEqual("17", response.StringId);
            Assert.AreSame(result, response.Result);
        });

    [TestMethod]
    public void ServerDecoder_InvalidEnvelopes_ReportHeaderAndNullIdErrors()
        => WithServerDecoders(() =>
        {
            Dictionary<string, object?> fields = Envelope("custom/method", new Dictionary<string, object?>());
            fields["jsonrpc"] = "1.0";
            Assert.AreEqual("jsonrpc field is not valid", Assert.ThrowsExactly<MessageFormatException>(
                () => SerializerUtilities.Deserialize<RpcMessage>(fields)).Message);
            fields["jsonrpc"] = "2.0";
            fields["id"] = null;
            Assert.AreEqual("'id' field cannot be null", Assert.ThrowsExactly<MessageFormatException>(
                () => SerializerUtilities.Deserialize<RpcMessage>(fields)).Message);
            fields["id"] = "007";
            Assert.AreEqual("id field should be a string or an int", Assert.ThrowsExactly<MessageFormatException>(
                () => SerializerUtilities.Deserialize<RpcMessage>(fields)).Message);
            fields.Remove("id");
            fields["method"] = null;
            Assert.ThrowsExactly<MessageFormatException>(() => SerializerUtilities.Deserialize<RpcMessage>(fields));
        });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ServerDecoder_InitializeRequest_PreservesIdentityCapabilitiesAndVersionOrder(bool withVersions)
        => WithServerDecoders(() =>
        {
            Dictionary<string, object?> fields = InitializeFields();
            if (withVersions)
            {
                fields["protocolVersions"] = new object[] { "1.0", "future" };
            }

            InitializeRequestArgs request = SerializerUtilities.Deserialize<InitializeRequestArgs>(fields);

            Assert.AreEqual(42, request.ProcessId);
            Assert.AreEqual(new ClientInfo("client", "4.3"), request.ClientInfo);
            Assert.AreEqual(new ClientCapabilities(true, false) { ShowMessage = true, SupportsTestNodeHierarchy = true }, request.Capabilities);
            if (withVersions)
            {
                Assert.AreSequenceEqual(["1.0", "future"], request.ProtocolVersions);
            }
            else
            {
                Assert.IsNull(request.ProtocolVersions);
            }
        });

    [TestMethod]
    [DataRow("scalar", "'protocolVersions' field has wrong type (expected Array)")]
    [DataRow("entry", "'protocolVersions' entries must be strings")]
    public void ServerDecoder_InitializeVersions_RejectsWrongContainerAndEntryTypes(string scenario, string expected)
        => WithServerDecoders(() =>
        {
            Dictionary<string, object?> fields = InitializeFields();
            fields["protocolVersions"] = scenario == "scalar" ? 42 : new object[] { "1.0", 42 };

            Assert.AreEqual(expected, Assert.ThrowsExactly<MessageFormatException>(
                () => SerializerUtilities.Deserialize<InitializeRequestArgs>(fields)).Message);
        });

    [TestMethod]
    public void ServerDecoder_InitializeResponse_PreservesEveryServerCapability()
        => WithServerDecoders(() =>
        {
            var fields = new Dictionary<string, object?>
            {
                ["processId"] = 42,
                ["serverInfo"] = new Dictionary<string, object?> { ["name"] = "server", ["version"] = "4.3" },
                ["capabilities"] = new Dictionary<string, object?>
                {
                    ["testing"] = new Dictionary<string, object?>
                    {
                        ["supportsDiscovery"] = true,
                        ["experimental_multiRequestSupport"] = false,
                        ["vstestProvider"] = true,
                        ["attachmentsSupport"] = false,
                        ["multipleConnectionProvider"] = true,
                        ["showMessage"] = false,
                    },
                },
                ["protocolVersion"] = "1.0",
            };

            InitializeResponseArgs response = SerializerUtilities.Deserialize<InitializeResponseArgs>(fields);

            Assert.AreEqual(42, response.ProcessId);
            Assert.AreEqual(new ServerInfo("server", "4.3"), response.ServerInfo);
            Assert.AreEqual("1.0", response.ProtocolVersion);
            Assert.AreEqual(new ServerTestingCapabilities(true, false, true, false, true) { ShowMessage = false }, response.Capabilities.TestingCapabilities);
        });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ServerDecoder_RunAndDiscover_PreserveRunFilterAndEachNode(bool run)
        => WithServerDecoders(() =>
        {
            var fields = new Dictionary<string, object?>
            {
                ["runId"] = "11111111-2222-3333-4444-555555555555",
                ["filter"] = "Category=Fast",
                ["tests"] = new object[]
                {
                    new Dictionary<string, object?> { ["uid"] = "first", ["display-name"] = "First" },
                    new Dictionary<string, object?> { ["uid"] = "second", ["display-name"] = "Second" },
                },
            };

            RequestArgsBase request = run
                ? SerializerUtilities.Deserialize<RunRequestArgs>(fields)
                : SerializerUtilities.Deserialize<DiscoverRequestArgs>(fields);
            Assert.AreEqual(new Guid("11111111-2222-3333-4444-555555555555"), request.RunId);
            Assert.AreEqual("Category=Fast", request.GraphFilter);
            Assert.IsNotNull(request.TestNodes);
            Assert.AreSequenceEqual(["first", "second"], request.TestNodes.Select(node => node.Uid.Value));
            Assert.AreSequenceEqual(["First", "Second"], request.TestNodes.Select(node => node.DisplayName));

            fields.Remove("tests");
            RequestArgsBase withoutTests = run
                ? SerializerUtilities.Deserialize<RunRequestArgs>(fields)
                : SerializerUtilities.Deserialize<DiscoverRequestArgs>(fields);
            Assert.IsNull(withoutTests.TestNodes);
        });

    [TestMethod]
    public void ServerDecoder_TestNodeLocation_PreservesIdentityFileAndLineRange()
        => WithServerDecoders(() =>
        {
            var fields = new Dictionary<string, object?>
            {
                ["uid"] = "node",
                ["display-name"] = "Node",
                ["location.file"] = "source.cs",
                ["location.line-start"] = 12,
                ["location.line-end"] = 34,
            };
            TestNode node = SerializerUtilities.Deserialize<TestNode>(fields);

            Assert.AreEqual("node", node.Uid.Value);
            Assert.AreEqual("Node", node.DisplayName);
            TestFileLocationProperty location = Assert.ContainsSingle(node.Properties.OfType<TestFileLocationProperty>());
            Assert.AreEqual("source.cs", location.FilePath);
            Assert.AreEqual(12, location.LineSpan.Start.Line);
            Assert.AreEqual(34, location.LineSpan.End.Line);
        });

    [TestMethod]
    [DataRow("file-type", "'location.file' field has wrong type (expected String)")]
    [DataRow("missing-start", "'location.file', 'location.line-start', and 'location.line-end' fields must be specified together as strings and integers")]
    [DataRow("missing-end", "'location.file', 'location.line-start', and 'location.line-end' fields must be specified together as strings and integers")]
    [DataRow("orphan-start", "'location.file', 'location.line-start', and 'location.line-end' fields must be specified together")]
    [DataRow("orphan-end", "'location.file', 'location.line-start', and 'location.line-end' fields must be specified together")]
    public void ServerDecoder_TestNodeLocation_RejectsEachIncompletePartition(string scenario, string expected)
        => WithServerDecoders(() =>
        {
            var fields = new Dictionary<string, object?> { ["uid"] = "node", ["display-name"] = "Node" };
            if (!scenario.StartsWith("orphan", StringComparison.Ordinal))
            {
                fields["location.file"] = scenario == "file-type" ? 42 : "source.cs";
            }

            if (scenario is not ("missing-start" or "orphan-end"))
            {
                fields["location.line-start"] = 12;
            }

            if (scenario is not ("missing-end" or "orphan-start"))
            {
                fields["location.line-end"] = 34;
            }

            Assert.AreEqual(expected, Assert.ThrowsExactly<MessageFormatException>(
                () => SerializerUtilities.Deserialize<TestNode>(fields)).Message);
        });

    [TestMethod]
    [DataRow("method")]
    [DataRow("result")]
    public void ServerDecoder_UncorrelatedError_RejectsEachConflictingEnvelopeField(string conflictingField)
        => WithServerDecoders(() =>
        {
            Dictionary<string, object?> fields = ErrorFields(null);
            fields[conflictingField] = conflictingField == "method" ? "custom/method" : new Dictionary<string, object?>();

            Assert.AreEqual(
                "An uncorrelated error response cannot contain 'method' or 'result'",
                Assert.ThrowsExactly<MessageFormatException>(() => SerializerUtilities.Deserialize<ErrorMessage>(fields)).Message);
            Assert.AreEqual(
                "An uncorrelated error response cannot contain 'method' or 'result'",
                Assert.ThrowsExactly<MessageFormatException>(() => SerializerUtilities.Deserialize<RpcMessage>(fields)).Message);
        });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ServerDecoder_Error_PreservesCorrelationAndData(bool correlated)
        => WithServerDecoders(() =>
        {
            Dictionary<string, object?> fields = ErrorFields(correlated ? "17" : null);
            var data = new Dictionary<string, object?> { ["detail"] = "value" };
            Assert.IsInstanceOfType<IDictionary<string, object?>>(fields["error"])["data"] = data;
            ErrorMessage message = Assert.IsInstanceOfType<ErrorMessage>(SerializerUtilities.Deserialize<RpcMessage>(fields));

            Assert.AreEqual(correlated ? 17 : null, message.Id);
            Assert.AreEqual(correlated ? "17" : null, message.StringId);
            Assert.AreEqual(-42, message.ErrorCode);
            Assert.AreEqual("failure", message.Message);
            Assert.AreSame(data, message.Data);

            fields["jsonrpc"] = "1.0";
            Assert.AreEqual("jsonrpc field is not valid", Assert.ThrowsExactly<MessageFormatException>(
                () => SerializerUtilities.Deserialize<ErrorMessage>(fields)).Message);
            fields["jsonrpc"] = "2.0";
            fields.Remove("id");
            Assert.AreEqual("'id' field is missing", Assert.ThrowsExactly<MessageFormatException>(
                () => SerializerUtilities.Deserialize<ErrorMessage>(fields)).Message);
        });

    private static Dictionary<string, object?> Envelope(string method, object parameters)
        => new() { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters };

    private static Dictionary<string, object?> InitializeFields()
        => new()
        {
            ["processId"] = 42,
            ["clientInfo"] = new Dictionary<string, object?> { ["name"] = "client", ["version"] = "4.3" },
            ["capabilities"] = new Dictionary<string, object?>
            {
                ["testing"] = new Dictionary<string, object?>
                {
                    ["debuggerProvider"] = true,
                    ["isStateful"] = false,
                    ["showMessage"] = true,
                    ["supportsTestNodeHierarchy"] = true,
                },
            },
        };

    private static Dictionary<string, object?> ErrorFields(object? id)
        => new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new Dictionary<string, object?> { ["code"] = -42, ["message"] = "failure" },
        };

    private static void WithServerDecoders(Action assertions)
    {
        SerializerUtilities.RegisterClientSerializers();
        IDictionary table = Assert.IsInstanceOfType<IDictionary>(typeof(SerializerUtilities)
            .GetField("Deserializers", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null));
        var saved = new Hashtable(table);
        try
        {
            typeof(SerializerUtilities).GetMethod("RegisterDeserializers", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, null);
            assertions();
        }
        finally
        {
            table.Clear();
            foreach (DictionaryEntry entry in saved)
            {
                table.Add(entry.Key, entry.Value);
            }
        }
    }
}

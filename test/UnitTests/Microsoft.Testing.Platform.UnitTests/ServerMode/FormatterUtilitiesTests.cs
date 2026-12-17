// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.ServerMode;

using TestNode = Microsoft.Testing.Platform.Extensions.Messages.TestNode;
using TestNodeUid = Microsoft.Testing.Platform.Extensions.Messages.TestNodeUid;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class FormatterUtilitiesTests
{
    [TestMethod]
    [DataRow(JsonRpcMethods.ClientLog)]
    [DataRow(JsonRpcMethods.ClientShowMessage)]
    public async Task Serialize_OutputNotificationsKeepTheSamePayload(string method)
    {
        string json = await _formatter.SerializeAsync(new NotificationMessage(
            method, new LogEventArgs(new ServerLogMessage(LogLevel.Information, "plain μ"))));
        IDictionary<string, object?> properties =
#if NETCOREAPP
            Deserialize<IDictionary<string, object?>>(json);
#else
            Assert.IsInstanceOfType<IDictionary<string, object?>>(Jsonite.Json.Deserialize(json));
#endif
        Assert.AreEqual(method, properties[JsonRpcStrings.Method]);
        var parameters = (IDictionary<string, object?>)properties[JsonRpcStrings.Params]!;
        Assert.HasCount(2, parameters);
        Assert.AreEqual("Information", parameters[JsonRpcStrings.Level]);
        Assert.AreEqual("plain μ", parameters[JsonRpcStrings.Message]);
    }

    [TestMethod]
    [DataRow("", null)]
    [DataRow("\"showMessage\":null,", null)]
    [DataRow("\"showMessage\":false,", false)]
    [DataRow("\"showMessage\":true,", true)]
    public void Deserialize_ShowMessage_RequestPreservesOptionalValue(string capability, bool? expected)
    {
        string json = $$"""
            {"processId":1,"clientInfo":{"name":"client","version":"1"},"capabilities":{ "testing":{ {{capability}} "debuggerProvider":false} } }
            """;

        Assert.AreEqual(expected, Deserialize<InitializeRequestArgs>(json).Capabilities.ShowMessage);
    }

    [TestMethod]
    [DataRow("", null)]
    [DataRow("\"supportsTestNodeHierarchy\":false,", false)]
    [DataRow("\"supportsTestNodeHierarchy\":true,", true)]
    public void Deserialize_TestNodeHierarchy_RequestPreservesOptionalValue(string capability, bool? expected)
    {
        string json = $$"""
            {"processId":1,"clientInfo":{"name":"client","version":"1"},"capabilities":{ "testing":{ {{capability}} "debuggerProvider":false} } }
            """;

        Assert.AreEqual(expected, Deserialize<InitializeRequestArgs>(json).Capabilities.SupportsTestNodeHierarchy);
    }

    [TestMethod]
    [DataRow("\"true\"")]
    [DataRow("1")]
    [DataRow("{}")]
    [DataRow("[]")]
    public void Deserialize_ShowMessage_InvalidRequestValueIsRejected(string value)
    {
        string json = $$"""
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":1,"clientInfo":{"name":"client","version":"1"},"capabilities":{"testing":{"showMessage":{{value}},"debuggerProvider":false} } } }
            """;

        RequestMessage request = Assert.IsInstanceOfType<RequestMessage>(Deserialize<RpcMessage>(json));
        InvalidRequestParamsArgs error = Assert.IsInstanceOfType<InvalidRequestParamsArgs>(request.Params);
        Assert.AreEqual(ErrorCodes.InvalidParams, error.ErrorCode);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Serialize_ShowMessage_ResponseRoundTripsOptionalAcknowledgement(bool? applied)
    {
        ServerCapabilities capabilities = new(new ServerTestingCapabilities(true, false, false, true, false)
        {
            ShowMessage = applied,
        });

        string json = await _formatter.SerializeAsync(capabilities);
        Assert.AreEqual(applied, Deserialize<ServerCapabilities>(json).TestingCapabilities.ShowMessage);
        Assert.AreEqual(applied.HasValue, json.Contains("\"showMessage\""));
        IDictionary<string, object?> properties = SerializerUtilities.Serialize(capabilities);
        Assert.IsFalse(properties.ContainsKey(JsonRpcStrings.ShowMessage));
        IDictionary<string, object?> testing = Assert.IsInstanceOfType<IDictionary<string, object?>>(properties[JsonRpcStrings.Testing]);
        Assert.AreEqual(applied.HasValue, testing.ContainsKey(JsonRpcStrings.ShowMessage));
        Assert.AreEqual(applied, SerializerUtilities.Deserialize<ServerCapabilities>(properties).TestingCapabilities.ShowMessage);
        if (applied is null)
        {
            testing[JsonRpcStrings.ShowMessage] = null;
            Assert.IsNull(SerializerUtilities.Deserialize<ServerCapabilities>(properties).TestingCapabilities.ShowMessage);
            string explicitNull = json.Replace(" ", string.Empty).Replace("\"testing\":{", "\"testing\":{\"showMessage\":null,");
            Assert.Contains("\"showMessage\":null", explicitNull);
            Assert.IsNull(Deserialize<ServerCapabilities>(explicitNull).TestingCapabilities.ShowMessage);
        }
    }

    [TestMethod]
    [DataRow("true")]
    [DataRow("false")]
    [DataRow("null")]
    [DataRow("\"ignored\"")]
    public async Task ShowMessage_TopLevelPropertyIsIgnored(string value)
    {
        string request = $$"""
            {"processId":1,"clientInfo":{"name":"client","version":"1"},"capabilities":{"showMessage":{{value}},"testing":{"debuggerProvider":false} } }
            """;
        Assert.IsNull(Deserialize<InitializeRequestArgs>(request).Capabilities.ShowMessage);

        ServerCapabilities capabilities = new(new ServerTestingCapabilities(true, false, false, true, false));
        string response = await _formatter.SerializeAsync(capabilities);
        Assert.IsNull(Deserialize<ServerCapabilities>(response.Insert(1, $"\"showMessage\":{value},")).TestingCapabilities.ShowMessage);
        IDictionary<string, object?> properties = SerializerUtilities.Serialize(capabilities);
        properties[JsonRpcStrings.ShowMessage] = true;
        Assert.IsNull(SerializerUtilities.Deserialize<ServerCapabilities>(properties).TestingCapabilities.ShowMessage);
    }

    private readonly IMessageFormatter _formatter = FormatterUtilities.CreateFormatter();

    public static IEnumerable<object[]> SerializerTypesForDynamicData
        => SerializerUtilities.SerializerTypes.Select(x => new object[] { x });

    /// <summary>
    /// Feeds a JSON string to the formatter the way the transport does. On .NET the formatter consumes UTF-8
    /// bytes (Content-Length counts bytes, and that is what System.Text.Json parses); the Jsonite formatter
    /// used elsewhere only accepts a string. Wrapping it here keeps that split out of every call site.
    /// </summary>
    private T Deserialize<T>(string json)
#if NETCOREAPP
        => _formatter.Deserialize<T>(Encoding.UTF8.GetBytes(json).AsMemory());
#else
        => _formatter.Deserialize<T>(json);
#endif

    public FormatterUtilitiesTests()
        =>
#if NETCOREAPP
        Assert.AreEqual("System.Text.Json", _formatter.Id);
#else
        Assert.AreEqual("Jsonite", _formatter.Id);
#endif

    [TestMethod]
    public async Task Serialize_TestNodeStateChangedEventArgs_NullChanges_PreservesNull()
    {
        TestNodeStateChangedEventArgs message = new(Guid.Empty, null);

        IDictionary<string, object?> properties = SerializerUtilities.Serialize(message);
        string serialized = (await _formatter.SerializeAsync(message)).Replace(" ", string.Empty);

        Assert.IsNull(properties[JsonRpcStrings.Changes]);
        Assert.AreEqual("""{"runId":"00000000-0000-0000-0000-000000000000","changes":null}""", serialized);
    }

    [TestMethod]
    public async Task Serialize_TestNodeStateChangedEventArgs_EmptyChanges_PreservesEmptyObjectList()
    {
        TestNodeStateChangedEventArgs message = new(Guid.Empty, []);

        IDictionary<string, object?> properties = SerializerUtilities.Serialize(message);
        string serialized = (await _formatter.SerializeAsync(message)).Replace(" ", string.Empty);

        List<object> changes = Assert.IsInstanceOfType<List<object>>(properties[JsonRpcStrings.Changes]);
        Assert.IsEmpty(changes);
        Assert.AreEqual("""{"runId":"00000000-0000-0000-0000-000000000000","changes":[]}""", serialized);
    }

    [TestMethod]
    public async Task Serialize_TestNodeStateChangedEventArgs_Changes_PreservesOrderObjectTypesAndSource()
    {
        TestNodeUpdateMessage first = CreateTestNodeUpdate("first");
        TestNodeUpdateMessage second = CreateTestNodeUpdate("second");
        TestNodeUpdateMessage[] source = [first, second];
        TestNodeStateChangedEventArgs message = new(Guid.Empty, source);

        IDictionary<string, object?> properties = SerializerUtilities.Serialize(message);
        string serialized = (await _formatter.SerializeAsync(message)).Replace(" ", string.Empty);

        List<object> changes = Assert.IsInstanceOfType<List<object>>(properties[JsonRpcStrings.Changes]);
        Assert.HasCount(2, changes);
        IDictionary<string, object?> firstSerializedChange = Assert.IsInstanceOfType<IDictionary<string, object?>>(changes[0]);
        IDictionary<string, object?> secondSerializedChange = Assert.IsInstanceOfType<IDictionary<string, object?>>(changes[1]);
        IDictionary<string, object?> firstSerializedNode = Assert.IsInstanceOfType<IDictionary<string, object?>>(firstSerializedChange[JsonRpcStrings.Node]);
        IDictionary<string, object?> secondSerializedNode = Assert.IsInstanceOfType<IDictionary<string, object?>>(secondSerializedChange[JsonRpcStrings.Node]);
        Assert.AreEqual("first", firstSerializedNode[JsonRpcStrings.Uid]);
        Assert.AreEqual("second", secondSerializedNode[JsonRpcStrings.Uid]);
        Assert.AreSame(first, source[0]);
        Assert.AreSame(second, source[1]);
        Assert.AreEqual(
            """{"runId":"00000000-0000-0000-0000-000000000000","changes":[{"node":{"uid":"first","display-name":"first","node-type":"group"},"parent":null},{"node":{"uid":"second","display-name":"second","node-type":"group"},"parent":null}]}""",
            serialized);
    }

    [TestMethod]
    public void CanDeserializeTaskResponse()
    {
        RpcMessage msg = Deserialize<RpcMessage>("""
            {
                "jsonrpc": "2.0",
                "id": 1,
                "result": null
            }
            """);

        var response = (ResponseMessage)msg;
        Assert.AreEqual(1, response.Id);
        Assert.IsNull(response.Result);
    }

    [TestMethod]
    public void CanDeserializeNumericStringRequestId()
    {
        RpcMessage message = Deserialize<RpcMessage>(
            """
            {
                "jsonrpc": "2.0",
                "id": "42",
                "method": "testing/unknown"
            }
            """);

        RequestMessage request = Assert.IsInstanceOfType<RequestMessage>(message);
        Assert.AreEqual(42, request.Id);
        Assert.AreEqual("42", request.StringId);
    }

    [DataRow("1.0", 1)]
    [DataRow("1e0", 1)]
    [DataRow("-2.000", -2)]
    [TestMethod]
    public void CanDeserializeIntegralNumericRequestId(string serializedId, int expectedId)
    {
        RpcMessage message = Deserialize<RpcMessage>(
            $$"""
            {
                "jsonrpc": "2.0",
                "id": {{serializedId}},
                "method": "testing/unknown"
            }
            """);

        RequestMessage request = Assert.IsInstanceOfType<RequestMessage>(message);
        Assert.AreEqual(expectedId, request.Id);
        Assert.IsNull(request.StringId);
    }

    [DataRow("1.00000000000000001")]
    [DataRow("1.0000000000000000000000000000001")]
    [DataRow("1e-1")]
    [DataRow("2147483648.0")]
    [TestMethod]
    public void RejectsNonIntegralOrOutOfRangeNumericRequestId(string serializedId)
        => Assert.ThrowsExactly<MessageFormatException>(() => Deserialize<RpcMessage>(
            $$"""
            {
                "jsonrpc": "2.0",
                "id": {{serializedId}},
                "method": "testing/unknown"
            }
            """));

    [TestMethod]
    public async Task NumericStringId_IsPreservedInResponsesAndErrors()
    {
        ResponseMessage response = new(42, Result: null) { StringId = "42" };
        ErrorMessage error = new(42, ErrorCodes.InvalidRequest, "invalid", Data: null) { StringId = "42" };

        string serializedResponse = (await _formatter.SerializeAsync(response)).Replace(" ", string.Empty);
        string serializedError = (await _formatter.SerializeAsync(error)).Replace(" ", string.Empty);

        Assert.Contains("\"id\":\"42\"", serializedResponse);
        Assert.Contains("\"id\":\"42\"", serializedError);
    }

    [TestMethod]
    public void CanDeserializeNumericStringCancellationId()
    {
        RpcMessage message = Deserialize<RpcMessage>(
            """
            {
                "jsonrpc": "2.0",
                "method": "$/cancelRequest",
                "params": {
                    "id": "42"
                }
            }
            """);

        NotificationMessage notification = Assert.IsInstanceOfType<NotificationMessage>(message);
        CancelRequestArgs args = Assert.IsInstanceOfType<CancelRequestArgs>(notification.Params);
        Assert.AreEqual(42, args.CancelRequestId);
        Assert.AreEqual("42", args.StringId);
    }

    [TestMethod]
    public void CanDeserializeIntegralNumericCancellationId()
    {
        RpcMessage message = Deserialize<RpcMessage>(
            """
            {
                "jsonrpc": "2.0",
                "method": "$/cancelRequest",
                "params": {
                    "id": 42.0
                }
            }
            """);

        NotificationMessage notification = Assert.IsInstanceOfType<NotificationMessage>(message);
        CancelRequestArgs args = Assert.IsInstanceOfType<CancelRequestArgs>(notification.Params);
        Assert.AreEqual(42, args.CancelRequestId);
        Assert.IsNull(args.StringId);
    }

    [TestMethod]
    public void NullRequestId_IsRejected()
        => Assert.ThrowsExactly<MessageFormatException>(() => Deserialize<RpcMessage>(
            """
            {
                "jsonrpc": "2.0",
                "id": null,
                "method": "testing/unknown"
            }
            """));

    [TestMethod]
    public void DeserializeInitializeRequest_NullProtocolVersions_UsesLegacyNegotiation()
    {
        RpcMessage message = Deserialize<RpcMessage>(
            """
            {
                "jsonrpc": "2.0",
                "id": 1,
                "method": "initialize",
                "params": {
                    "processId": 32,
                    "clientInfo": { "name": "test-client", "version": "1.0.0" },
                    "capabilities": {
                        "testing": {
                            "debuggerProvider": false
                        }
                    },
                    "protocolVersions": null
                }
            }
            """);

        InitializeRequestArgs request = Assert.IsInstanceOfType<RequestMessage>(message).Params
            as InitializeRequestArgs
            ?? throw new InvalidOperationException("Expected typed initialize request arguments.");
        Assert.IsNull(request.ProtocolVersions);
    }

    [DataRow("\"1.0.0\"")]
    [DataRow("[1]")]
    [DataRow("[null]")]
    [TestMethod]
    public void DeserializeInitializeRequest_InvalidProtocolVersions_CapturesInvalidParams(string protocolVersions)
    {
        RpcMessage message = Deserialize<RpcMessage>(
            $$"""
            {
                "jsonrpc": "2.0",
                "id": 1,
                "method": "initialize",
                "params": {
                    "processId": 32,
                    "clientInfo": { "name": "test-client", "version": "1.0.0" },
                    "capabilities": {
                        "testing": {
                            "debuggerProvider": false
                        }
                    },
                    "protocolVersions": {{protocolVersions}}
                }
            }
            """);

        RequestMessage request = Assert.IsInstanceOfType<RequestMessage>(message);
        InvalidRequestParamsArgs invalidParams = Assert.IsInstanceOfType<InvalidRequestParamsArgs>(request.Params);
        Assert.AreEqual(ErrorCodes.InvalidParams, invalidParams.ErrorCode);
    }

    [DataRow(JsonRpcMethods.Initialize)]
    [DataRow(JsonRpcMethods.TestingDiscoverTests)]
    [DataRow(JsonRpcMethods.TestingRunTests)]
    [DataRow(JsonRpcMethods.CancelRequest)]
    [TestMethod]
    public void DeserializeKnownRequest_MissingParams_CapturesInvalidParams(string method)
    {
        RpcMessage message = Deserialize<RpcMessage>(
            $$"""
            {
                "jsonrpc": "2.0",
                "id": 1,
                "method": "{{method}}"
            }
            """);

        RequestMessage request = Assert.IsInstanceOfType<RequestMessage>(message);
        InvalidRequestParamsArgs invalidParams = Assert.IsInstanceOfType<InvalidRequestParamsArgs>(request.Params);
        Assert.AreEqual(ErrorCodes.InvalidParams, invalidParams.ErrorCode);
    }

    [TestMethod]
    public void DeserializeUnknownNotification_NonObjectParams_DropsParams()
    {
        RpcMessage message = Deserialize<RpcMessage>(
            """
            {
                "jsonrpc": "2.0",
                "method": "testing/unknown",
                "params": "not-an-object"
            }
            """);

        Assert.IsNull(Assert.IsInstanceOfType<NotificationMessage>(message).Params);
    }

    [DataRow("\"filter\": 42")]
    [DataRow("\"tests\": \"not-an-array\"")]
    [DataRow("\"tests\": [42]")]
    [DataRow("\"tests\": [{}]")]
    [DataRow("\"tests\": [{\"uid\": 42, \"display-name\": \"Test\"}]")]
    [DataRow("\"tests\": [{\"uid\": \"test\"}]")]
    [DataRow("\"tests\": [{\"uid\": null, \"display-name\": \"Test\"}]")]
    [DataRow("\"tests\": [{\"uid\": \"test\", \"display-name\": null}]")]
    [DataRow("\"tests\": [{\"uid\": \"\", \"display-name\": \"Test\"}]")]
    [DataRow("\"tests\": [{\"uid\": \"   \", \"display-name\": \"Test\"}]")]
    [DataRow("\"tests\": [{\"uid\": \"test\", \"display-name\": \"Test\", \"location.file\": null}]")]
    [DataRow("\"tests\": [{\"uid\": \"test\", \"display-name\": \"Test\", \"location.file\": \"file\", \"location.line-start\": null, \"location.line-end\": 2}]")]
    [DataRow("\"tests\": [{\"uid\": \"test\", \"display-name\": \"Test\", \"location.file\": \"file\"}]")]
    [DataRow("\"tests\": [{\"uid\": \"test\", \"display-name\": \"Test\", \"location.file\": \"file\", \"location.line-start\": 1}]")]
    [DataRow("\"tests\": [{\"uid\": \"test\", \"display-name\": \"Test\", \"location.line-start\": 1, \"location.line-end\": 2}]")]
    [TestMethod]
    public void DeserializeRunRequest_InvalidOptionalPropertyType_CapturesInvalidParams(string property)
    {
        RpcMessage message = Deserialize<RpcMessage>(
            $$"""
            {
                "jsonrpc": "2.0",
                "id": 1,
                "method": "testing/runTests",
                "params": {
                    "runId": "00000000-0000-0000-0000-000000000001",
                    {{property}}
                }
            }
            """);

        RequestMessage request = Assert.IsInstanceOfType<RequestMessage>(message);
        InvalidRequestParamsArgs invalidParams = Assert.IsInstanceOfType<InvalidRequestParamsArgs>(request.Params);
        Assert.AreEqual(ErrorCodes.InvalidParams, invalidParams.ErrorCode);
    }

    [TestMethod]
    public void DeserializeError_PrimitiveData_PreservesValue()
    {
        RpcMessage message = Deserialize<RpcMessage>(
            """
            {
                "jsonrpc": "2.0",
                "id": 1,
                "error": {
                    "code": -32600,
                    "message": "invalid",
                    "data": "detail"
                }
            }
            """);

        Assert.AreEqual("detail", Assert.IsInstanceOfType<ErrorMessage>(message).Data);
    }

    [TestMethod]
    [DataRow(-32700)]
    [DataRow(-32600)]
    [DataRow(-31001)]
    public void Deserialize_NullIdError_PreservesUncorrelatedPayload(int code)
    {
        string json = $$$$"""
            {"jsonrpc":"2.0","id":null,"error":{"code":{{{{code}}}},"message":"remote-error","data":{"detail":"preserved"}}}
            """;

        ErrorMessage error = Assert.IsInstanceOfType<ErrorMessage>(Deserialize<RpcMessage>(json));

        Assert.IsNull(error.Id);
        Assert.IsNull(error.StringId);
        Assert.AreEqual(code, error.ErrorCode);
        Assert.AreEqual("remote-error", error.Message);
        IDictionary<string, object?> data = Assert.IsInstanceOfType<IDictionary<string, object?>>(error.Data);
        Assert.AreEqual("preserved", data["detail"]);
        Assert.HasCount(1, data);
    }

    [TestMethod]
    public async Task Serialize_NullIdError_EmitsExplicitNullId()
    {
        ErrorMessage error = new(null, ErrorCodes.ParseError, "parse-error", null);
        IDictionary<string, object?> properties = SerializerUtilities.Serialize(error);

        Assert.ContainsDictionaryEntry(JsonRpcStrings.Id, null, properties);
        Assert.AreEqual(
            """{"jsonrpc":"2.0","id":null,"error":{"code":-32700,"data":{},"message":"parse-error"}}""",
            (await _formatter.SerializeAsync(error)).Replace(" ", string.Empty));
    }

    [TestMethod]
    [DataRow("0", 0, null)]
    [DataRow("\"0\"", 0, "0")]
    [DataRow("-2147483648", int.MinValue, null)]
    [DataRow("\"-2147483648\"", int.MinValue, "-2147483648")]
    [DataRow("2147483647", int.MaxValue, null)]
    [DataRow("\"2147483647\"", int.MaxValue, "2147483647")]
    public void Deserialize_CorrelatedError_PreservesIdKind(string rawId, int expectedId, string? expectedStringId)
    {
        string json = $$$"""
            {"jsonrpc":"2.0","id":{{{rawId}}},"error":{"code":-32700,"message":"parse-error"}}
            """;

        ErrorMessage error = Assert.IsInstanceOfType<ErrorMessage>(Deserialize<RpcMessage>(json));

        Assert.AreEqual(expectedId, error.Id);
        Assert.AreEqual(expectedStringId, error.StringId);
    }

    [TestMethod]
    [DataRow("result")]
    [DataRow("method")]
    [DataRow("null-method")]
    [DataRow("null-error")]
    [DataRow("array-error")]
    [DataRow("missing-code")]
    [DataRow("null-code")]
    [DataRow("string-code")]
    [DataRow("fractional-code")]
    [DataRow("out-of-range-code")]
    [DataRow("missing-message")]
    [DataRow("null-message")]
    [DataRow("non-string-message")]
    public void Deserialize_NullIdError_RejectsInvalidEnvelope(string scenario)
    {
        string json = scenario switch
        {
            "result" => """{"jsonrpc":"2.0","id":null,"result":null,"error":{"code":-32700,"message":"parse-error"}}""",
            "method" => """{"jsonrpc":"2.0","id":null,"method":"custom","error":{"code":-32700,"message":"parse-error"}}""",
            "null-method" => """{"jsonrpc":"2.0","id":null,"method":null,"error":{"code":-32700,"message":"parse-error"}}""",
            "null-error" => """{"jsonrpc":"2.0","id":null,"error":null}""",
            "array-error" => """{"jsonrpc":"2.0","id":null,"error":[]}""",
            "missing-code" => """{"jsonrpc":"2.0","id":null,"error":{"message":"parse-error"}}""",
            "null-code" => """{"jsonrpc":"2.0","id":null,"error":{"code":null,"message":"parse-error"}}""",
            "string-code" => """{"jsonrpc":"2.0","id":null,"error":{"code":"-32700","message":"parse-error"}}""",
            "fractional-code" => """{"jsonrpc":"2.0","id":null,"error":{"code":-32700.5,"message":"parse-error"}}""",
            "out-of-range-code" => """{"jsonrpc":"2.0","id":null,"error":{"code":2147483648,"message":"parse-error"}}""",
            "missing-message" => """{"jsonrpc":"2.0","id":null,"error":{"code":-32700}}""",
            "null-message" => """{"jsonrpc":"2.0","id":null,"error":{"code":-32700,"message":null}}""",
            "non-string-message" => """{"jsonrpc":"2.0","id":null,"error":{"code":-32700,"message":42}}""",
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        Assert.ThrowsExactly<MessageFormatException>(() => Deserialize<RpcMessage>(json));
        Assert.ThrowsExactly<MessageFormatException>(() => Deserialize<ErrorMessage>(json));
    }

    [TestMethod]
    public void Deserialize_MissingErrorId_RemainsInvalid()
        => Assert.ThrowsExactly<MessageFormatException>(() => Deserialize<RpcMessage>(
            """{"jsonrpc":"2.0","error":{"code":-32700,"message":"parse-error"}}"""));

    [TestMethod]
    public void Deserialize_NullSuccessId_RemainsInvalid()
        => Assert.ThrowsExactly<MessageFormatException>(() => Deserialize<RpcMessage>(
            """{"jsonrpc":"2.0","id":null,"result":null}"""));

    [TestMethod]
    public void Deserialize_NullCancellationId_RemainsInvalid()
        => Assert.ThrowsExactly<MessageFormatException>(() => Deserialize<CancelRequestArgs>("""{"id":null}"""));

    [TestMethod]
    public void DeserializeInitializeResponse_NonStringProtocolVersion_Throws()
    {
        const string Json = """
            {
                "processId": 1,
                "serverInfo": {
                    "name": "server",
                    "version": "1.2.3"
                },
                "capabilities": {
                    "testing": {
                        "supportsDiscovery": true,
                        "experimental_multiRequestSupport": false,
                        "vstestProvider": false,
                        "attachmentsSupport": true,
                        "multipleConnectionProvider": false
                    }
                },
                "protocolVersion": 1
            }
            """;

        Assert.Throws<MessageFormatException>(() => Deserialize<InitializeResponseArgs>(Json));
    }

    [TestMethod]
    public async Task Serialize_TestNodeWithRetryAttempt_EmitsRetryProperties()
    {
        // An unhandled property falls through the serializer's type chain and is silently dropped, which would
        // leave a server-mode client unable to tell repeated updates for the same uid apart. Both serializer
        // implementations (System.Text.Json on .NET, Jsonite on .NET Framework) must carry the attribution.
        var testNode = new TestNode
        {
            Uid = new TestNodeUid("uid"),
            DisplayName = "DisplayName",
            Properties = new PropertyBag(
                PassedTestNodeStateProperty.CachedInstance,
                new RetryAttemptProperty(2, isSuperseded: false)),
        };

        string serialized = (await _formatter.SerializeAsync(testNode)).Replace(" ", string.Empty);

        Assert.Contains("\"retry.attempt\":2", serialized, serialized);
        Assert.Contains("\"retry.is-superseded\":false", serialized, serialized);
    }

    [TestMethod]
    [DynamicData(
        nameof(TestNodeTimingData.Cases),
        typeof(TestNodeTimingData),
        DynamicDataDisplayName = nameof(TestNodeTimingData.GetDisplayName),
        DynamicDataDisplayNameDeclaringType = typeof(TestNodeTimingData))]
    public async Task Serialize_TestNodeTiming_PreservesUtcPresenceDurationAndState(string caseName)
    {
        var data = TestNodeTimingData.Create(caseName);
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        try
        {
            // CurrentCulture is ExecutionContext-local on all these TFMs, including net462.
            // Do not change the process-wide default or serialize otherwise independent tests.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(data.CultureName);

            // On .NET the formatter overrides this serializer. Assert the dictionary directly so both
            // implementations are covered there, as well as real Jsonite formatting on net462.
            string serialized = await _formatter.SerializeAsync(data.TestNode);
            IDictionary<string, object?> properties = SerializerUtilities.Serialize(data.TestNode);
            Assert.AreEqual(data.ExpectedDuration.HasValue, properties.ContainsKey("time.duration-ms"), caseName);
            if (data.ExpectedDuration is { } duration)
            {
                Assert.AreEqual(duration, properties["time.duration-ms"], caseName);
            }

            Assert.AreEqual(data.ExpectedStartUtc is not null, properties.ContainsKey("time.start-utc"), caseName);
            if (data.ExpectedStartUtc is { } startUtc)
            {
                Assert.AreEqual(startUtc, properties["time.start-utc"], caseName);
            }

            Assert.AreEqual(data.ExpectedStopUtc is not null, properties.ContainsKey("time.stop-utc"), caseName);
            if (data.ExpectedStopUtc is { } stopUtc)
            {
                Assert.AreEqual(stopUtc, properties["time.stop-utc"], caseName);
            }

            Assert.AreEqual(data.ExpectedJson, serialized, caseName);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [TestMethod]
    public async Task Serialize_TestNodeWithSupersededRetryAttempt_EmitsIsSupersededTrue()
    {
        var testNode = new TestNode
        {
            Uid = new TestNodeUid("uid"),
            DisplayName = "DisplayName",
            Properties = new PropertyBag(
                new FailedTestNodeStateProperty("boom"),
                new RetryAttemptProperty(1, isSuperseded: true)),
        };

        string serialized = (await _formatter.SerializeAsync(testNode)).Replace(" ", string.Empty);

        Assert.Contains("\"retry.attempt\":1", serialized, serialized);
        Assert.Contains("\"retry.is-superseded\":true", serialized, serialized);
    }

    [TestMethod]
    public async Task Serialize_TestsAttachmentsWithoutRunId_PreservesLegacyShape()
    {
        TestsAttachments attachments = new([new RunTestAttachment("uri", "producer", "type", "name", null)]);

        string serialized = (await _formatter.SerializeAsync(attachments)).Replace(" ", string.Empty);

        Assert.AreEqual(
            """{"attachments":[{"uri":"uri","producer":"producer","type":"type","display-name":"name","description":null}]}""",
            serialized);
    }

    [DynamicData(nameof(SerializerTypesForDynamicData), DynamicDataDisplayName = nameof(FormatSerializerTypes))]
    [TestMethod]
    public async Task SerializeDeserialize_Succeed(Type type)
    {
        object instanceToSerialize = CreateInstance(type);
        string instanceSerialized = await _formatter.SerializeAsync(instanceToSerialize);
        AssertSerialize(type, instanceSerialized.Replace(" ", string.Empty));
        Type? deserializer = SerializerUtilities.DeserializerTypes.SingleOrDefault(x => x == type);
        if (deserializer is not null)
        {
            object instanceDeserialized = Deserialize(deserializer, instanceSerialized);
            if (!HasCustomDeserializeAssert(type))
            {
                Assert.AreEqual(instanceToSerialize, instanceDeserialized);
            }
            else
            {
                CustomAssert(type, instanceDeserialized, instanceToSerialize);
            }
        }

        static bool HasCustomDeserializeAssert(Type type) => type == typeof(TestNode);
    }

    [TestMethod]
    public async Task Serialize_ExecutionCompletedTestNode_RemainsActionWithoutOutcome()
    {
        var testNode = new TestNode
        {
            Uid = "dropped-test",
            DisplayName = "DroppedTest",
            Properties = new PropertyBag(TestNodeExecutionCompletedProperty.CachedInstance),
        };

        string serialized = (await _formatter.SerializeAsync(testNode)).Replace(" ", string.Empty);

        Assert.AreEqual(
            """{"uid":"dropped-test","display-name":"DroppedTest","node-type":"action","execution-state":"discovered"}""",
            serialized);
    }

    [TestMethod]
    public async Task Serialize_FailedTestNodeWithAssertionFailureProperty_EmitsAssertValues()
    {
        // No exception at all: the assertion diff must still reach the client. This is the case the
        // Exception.Data channel structurally cannot express.
        var testNode = new TestNode
        {
            Uid = "failing-test",
            DisplayName = "FailingTest",
            Properties = new PropertyBag(
                new FailedTestNodeStateProperty("Assert.AreEqual failed."),
                new AssertionFailureProperty("5", "2")),
        };

        string serialized = (await _formatter.SerializeAsync(testNode)).Replace(" ", string.Empty);

        Assert.AreEqual(
            """{"uid":"failing-test","display-name":"FailingTest","node-type":"action","execution-state":"failed","error.message":"Assert.AreEqualfailed.","assert.actual":"2","assert.expected":"5"}""",
            serialized);
    }

    [TestMethod]
    public async Task Serialize_FailedTestNodeWithAssertionFailureProperty_PrefersPropertyOverExceptionData()
    {
        var exception = new InvalidOperationException("boom");
        exception.Data["assert.expected"] = "legacy expected";
        exception.Data["assert.actual"] = "legacy actual";

        var testNode = new TestNode
        {
            Uid = "failing-test",
            DisplayName = "FailingTest",
            Properties = new PropertyBag(
                new FailedTestNodeStateProperty(exception),
                new AssertionFailureProperty("5", "2")),
        };

        string serialized = (await _formatter.SerializeAsync(testNode)).Replace(" ", string.Empty);

        Assert.Contains("\"assert.actual\":\"2\"", serialized);
        Assert.Contains("\"assert.expected\":\"5\"", serialized);

        // Proves the property won rather than merely being present: an implementation that emitted both
        // channels would satisfy the two assertions above.
        Assert.DoesNotContain("legacy", serialized);
    }

    [TestMethod]
    public async Task Serialize_OneSidedAssertionFailureProperty_DoesNotSpliceInExceptionData()
    {
        // The property is authoritative as a whole; the missing half must serialize as empty rather than
        // falling back to an unrelated Exception.Data entry.
        var exception = new InvalidOperationException("boom");
        exception.Data["assert.expected"] = "legacy expected";
        exception.Data["assert.actual"] = "legacy actual";

        var testNode = new TestNode
        {
            Uid = "failing-test",
            DisplayName = "FailingTest",
            Properties = new PropertyBag(
                new FailedTestNodeStateProperty(exception),
                new AssertionFailureProperty("5", null)),
        };

        string serialized = (await _formatter.SerializeAsync(testNode)).Replace(" ", string.Empty);

        Assert.Contains("\"assert.expected\":\"5\"", serialized);
        Assert.Contains("\"assert.actual\":\"\"", serialized);
        Assert.DoesNotContain("legacy", serialized);
    }

    [TestMethod]
    public async Task Serialize_ExceptionStates_IncludeInnerExceptionMessagesAndStackTraces()
    {
        var innerException = new FixedStackTraceException("inner", "inner-stack");
        var exception = new FixedStackTraceException("outer", "outer-stack", innerException);
        string expectedMessage = $"explanation{Environment.NewLine} ---> {typeof(FixedStackTraceException).FullName}: inner";
        string expectedStackTrace = $"outer-stack{Environment.NewLine}--- Inner exception stack trace ({typeof(FixedStackTraceException).FullName}) ---{Environment.NewLine}inner-stack";

        (TestNodeStateProperty State, string ExecutionState)[] states =
        [
            (new FailedTestNodeStateProperty(exception, "explanation"), "failed"),
            (new ErrorTestNodeStateProperty(exception, "explanation"), "error"),
            (new TimeoutTestNodeStateProperty(exception, "explanation"), "timed-out"),
        ];

        foreach ((TestNodeStateProperty state, string executionState) in states)
        {
            var testNode = new TestNode
            {
                Uid = $"test-{executionState}",
                DisplayName = $"Test {executionState}",
                Properties = new PropertyBag(state),
            };

            IDictionary<string, object?> properties = SerializerUtilities.Serialize(testNode);
            string serialized = await _formatter.SerializeAsync(testNode);

            Assert.AreEqual(expectedMessage, properties["error.message"]);
            Assert.AreEqual(expectedStackTrace, properties["error.stacktrace"]);
            Assert.Contains(EscapeJsonString(expectedMessage), serialized);
            Assert.Contains(EscapeJsonString(expectedStackTrace), serialized);
        }
    }

    [TestMethod]
    public void FormatException_AggregateException_IncludesEveryBranch()
    {
        var firstException = new FixedStackTraceException("first", "first-stack");
        var secondException = new FixedStackTraceException("second", "second-stack");
        var aggregateException = new AggregateException("aggregate", firstException, secondException);

        (string? message, string? stackTrace) = SerializerUtilities.FormatException(null, aggregateException);

        Assert.AreEqual(
            string.Join(
                Environment.NewLine,
                aggregateException.Message,
                $" ---> {typeof(FixedStackTraceException).FullName}: first",
                $" ---> {typeof(FixedStackTraceException).FullName}: second"),
            message);
        Assert.AreEqual(
            string.Join(
                Environment.NewLine,
                $"--- Inner exception stack trace ({typeof(FixedStackTraceException).FullName}) ---",
                "first-stack",
                $"--- Inner exception stack trace ({typeof(FixedStackTraceException).FullName}) ---",
                "second-stack"),
            stackTrace);
    }

    [DataRow(typeof(DiscoverRequestArgs))]
    [DataRow(typeof(RunRequestArgs))]
    [TestMethod]
    public void DeserializeSpecificTypes(Type type)
    {
        string json = CreateSerializedInstance(type);
        Type? deserializer = SerializerUtilities.DeserializerTypes.SingleOrDefault(x => x == type);

        if (deserializer is not null)
        {
            object actual = Deserialize(deserializer, json);
            object expected = CreateInstance(type);

            if (type == typeof(DiscoverRequestArgs))
            {
                AssertRequestArgs(type, (DiscoverRequestArgs)actual, (DiscoverRequestArgs)expected);
            }
            else if (type == typeof(RunRequestArgs))
            {
                AssertRequestArgs(type, (RunRequestArgs)actual, (RunRequestArgs)expected);
            }
            else
            {
                Assert.AreEqual(expected, actual);
            }
        }
    }

    [DataRow(typeof(DiscoverRequestArgs))]
    [DataRow(typeof(RunRequestArgs))]
    [TestMethod]
    public void Deserialize_InvalidRunId_ThrowsMessageFormatException(Type type)
    {
        const string json = """
            {
                "runId": "not-a-guid"
            }
            """;

        Assert.Throws<MessageFormatException>(() => Deserialize(type, json));
    }

    [DataRow("testing/discoverTests", "\"runId\": 42")]
    [DataRow("testing/runTests", "\"runId\": 42")]
    [DataRow("testing/discoverTests", "")]
    [DataRow("testing/runTests", "")]
    [TestMethod]
    public void DeserializeRpcMessage_InvalidRunIdShape_CapturesInvalidParamsSentinel(string method, string runIdProperty)
    {
        string json = $$"""
            {
                "jsonrpc": "2.0",
                "id": 42,
                "method": "{{method}}",
                "params": {
                    {{runIdProperty}}
                }
            }
            """;

        RpcMessage msg = Deserialize<RpcMessage>(json);

        var request = (RequestMessage)msg;
        Assert.AreEqual(42, request.Id);
        Assert.AreEqual(method, request.Method);
        var invalid = (InvalidRequestParamsArgs)request.Params!;
        Assert.AreEqual(ErrorCodes.InvalidParams, invalid.ErrorCode);
    }

    [DataRow("testing/discoverTests")]
    [DataRow("testing/runTests")]
    [TestMethod]
    public void DeserializeRpcMessage_InvalidRunId_CapturesInvalidParamsSentinel(string method)
    {
        string json = $$"""
            {
                "jsonrpc": "2.0",
                "id": 42,
                "method": "{{method}}",
                "params": {
                    "runId": "not-a-guid"
                }
            }
            """;

        RpcMessage msg = Deserialize<RpcMessage>(json);

        var request = (RequestMessage)msg;
        Assert.AreEqual(42, request.Id);
        Assert.AreEqual(method, request.Method);
        var invalid = (InvalidRequestParamsArgs)request.Params!;
        Assert.AreEqual(ErrorCodes.InvalidParams, invalid.ErrorCode);
        Assert.Contains("runId", invalid.ErrorMessage);
    }

    private static void AssertRequestArgs<TRequestArgs>(Type type, TRequestArgs actualRequest, TRequestArgs expectedRequest)
        where TRequestArgs : RequestArgsBase
    {
        Assert.AreEqual(expectedRequest.RunId, actualRequest.RunId);
        Assert.AreEqual(expectedRequest.TestNodes?.Count, actualRequest.TestNodes?.Count);

        TestNode[]? actualTestNodes = actualRequest.TestNodes?.ToArray();
        TestNode[]? expectedTestNodes = expectedRequest.TestNodes?.ToArray();

        for (int i = 0; i < actualRequest.TestNodes?.Count; i++)
        {
            CustomAssert(typeof(TestNode), actualTestNodes?[i]!, expectedTestNodes?[i]!);
        }

        Assert.AreEqual(expectedRequest.GraphFilter, actualRequest.GraphFilter);
    }

    private static void CustomAssert(Type type, object instanceDeserialized, object originalObject)
    {
        if (type == typeof(TestNode))
        {
            var deserialized = (TestNode)instanceDeserialized;
            var original = (TestNode)originalObject;
            Assert.AreEqual(original.Uid, deserialized.Uid);
            Assert.AreEqual(original.DisplayName, deserialized.DisplayName);
            Assert.AreEqual(original.Properties.Single<TestFileLocationProperty>(), deserialized.Properties.Single<TestFileLocationProperty>());
        }
    }

    public static string? FormatSerializerTypes(MethodInfo methodInfo, object?[]? data)
        => (data?[0] as Type)?.Name;

    private static void AssertSerialize(Type type, string instanceSerialized)
    {
        string because = $"type {type} should serialize to the expected value";
        if (type == typeof(AttachDebuggerInfoArgs))
        {
            Assert.AreEqual("""{"processId":1}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(ProcessInfoArgs))
        {
            Assert.AreEqual("""{"Program":"program","Args":"arts","WorkingDirectory":"workingDir","EnvironmentVariables":[{"key":"value"}]}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(KeyValuePair<string, string>))
        {
            Assert.AreEqual("""{"key":"value"}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(TelemetryEventArgs))
        {
            Assert.AreEqual("""{"eventName":"eventName","metrics":{"key":1}}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(CancelRequestArgs))
        {
            Assert.AreEqual("""{"id":1}""", instanceSerialized, because);
            return;
        }

        if (type == typeof(LogEventArgs))
        {
            Assert.AreEqual("""{"level":"Warning","message":"Warning error"}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(TestNode))
        {
            Assert.AreEqual(TestNodeTimingData.EscapeUtcOffsets("""{"uid":"uid","display-name":"DisplayName","traits":[{"testmetadata-key":"testmetadata-value"}],"standardError":"textProperty2","standardOutput":"textProperty","time.duration-ms":0,"time.start-utc":"2023-01-01T01:01:01.0000000+00:00","time.stop-utc":"2023-01-01T01:01:01.0000000+00:00","location.type":"namespace.typeName","location.method":"methodName(param1,param2)","location.method-arity":0,"location.file":"filePath","location.line-start":1,"location.line-end":2,"key":"value","node-type":"action","execution-state":"failed","error.message":"sample","error.stacktrace":"","assert.actual":"","assert.expected":""}""").Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(TestNodeStateChangedEventArgs))
        {
            Assert.AreEqual("""{"runId":"00000000-0000-0000-0000-000000000000","changes":null}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(TestNodeUpdateMessage))
        {
            Assert.AreEqual(TestNodeTimingData.EscapeUtcOffsets("""{"node":{"uid":"uid","display-name":"DisplayName","traits":[{"testmetadata-key":"testmetadata-value"}],"standardError":"textProperty2","standardOutput":"textProperty","time.duration-ms":0,"time.start-utc":"2023-01-01T01:01:01.0000000+00:00","time.stop-utc":"2023-01-01T01:01:01.0000000+00:00","location.type":"namespace.typeName","location.method":"methodName(param1,param2)","location.method-arity":0,"location.file":"filePath","location.line-start":1,"location.line-end":2,"key":"value","node-type":"action","execution-state":"failed","error.message":"sample","error.stacktrace":"","assert.actual":"","assert.expected":""},"parent":"parent-uid"}""").Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(RunResponseArgs))
        {
            Assert.AreEqual("""{"attachments":[]}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(DiscoverResponseArgs))
        {
            Assert.AreEqual("""{}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(Artifact))
        {
            Assert.AreEqual("""{"uri":"Uri","producer":"Producer","type":"Type","display-name":"DisplayName","description":"Description"}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(ServerTestingCapabilities))
        {
            Assert.AreEqual("""{"supportsDiscovery":true,"experimental_multiRequestSupport":true,"vstestProvider":true,"attachmentsSupport":true,"multipleConnectionProvider":true,"supportsTestCoverageMessages":false}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(ServerCapabilities))
        {
            Assert.AreEqual("""{"testing":{"supportsDiscovery":true,"experimental_multiRequestSupport":true,"vstestProvider":true,"attachmentsSupport":true,"multipleConnectionProvider":true,"supportsTestCoverageMessages":false}}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(ServerInfo))
        {
            Assert.AreEqual("""{"name":"ServerInfo","version":"Version"}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(InitializeResponseArgs))
        {
            Assert.AreEqual("""{"processId":1,"serverInfo":{"name":"ServerInfoName","version":"Version"},"capabilities":{"testing":{"supportsDiscovery":true,"experimental_multiRequestSupport":true,"vstestProvider":true,"attachmentsSupport":true,"multipleConnectionProvider":true,"supportsTestCoverageMessages":false}},"protocolVersion":"1.0.0"}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(ErrorMessage))
        {
            // Per JSON-RPC 2.0 §5.1, "code" must only appear inside the nested "error" object,
            // never at the top level of the response envelope.
            Assert.AreEqual("""{"jsonrpc":"2.0","id":1,"error":{"code":2,"data":{},"message":"This is error"}}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(NotificationMessage))
        {
            Assert.AreEqual("""{"jsonrpc":"2.0","method":"testing/discoverTests","params":null}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(ResponseMessage))
        {
            Assert.AreEqual("""{"jsonrpc":"2.0","id":1,"result":null}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(RequestMessage))
        {
            Assert.AreEqual("""{"jsonrpc":"2.0","id":1,"method":"testing/discoverTests","params":null}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(TestsAttachments))
        {
            Assert.AreEqual("""{"attachments":[{"uri":"Uri","producer":"Producer","type":"Type","display-name":"DisplayName","description":"Description"}]}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(RunTestAttachment))
        {
            Assert.AreEqual("""{"uri":"Uri","producer":"Producer","type":"Type","display-name":"DisplayName","description":"Description"}""".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        if (type == typeof(object))
        {
            Assert.AreEqual("{}".Replace(" ", string.Empty), instanceSerialized, because);
            return;
        }

        throw new NotImplementedException($"Assertion not implemented '{type}', value to assert:\n{instanceSerialized}");
    }

    private static string CreateSerializedInstance(Type type) => type == typeof(DiscoverRequestArgs) || type == typeof(RunRequestArgs)
            ? """
            {
                "runId":"00000000-0000-0000-0000-000000000000",
                "tests":[
                    {
                        "uid":"UnitTest1.TestMethod1",
                        "display-name":"test1",
                        "location.file":"filePath",
                        "location.line-start":1,
                        "location.line-end":2
                    }
                    ]
                }
            """
            : throw new NotImplementedException($"Serialized instance doesn't exist for '{type}'");

    private static object CreateInstance(Type type)
    {
        if (type == typeof(AttachDebuggerInfoArgs))
        {
            return new AttachDebuggerInfoArgs(1);
        }

        if (type == typeof(ProcessInfoArgs))
        {
            return new ProcessInfoArgs("program", "arts", "workingDir", new Dictionary<string, string?> { ["key"] = "value" });
        }

        if (type == typeof(KeyValuePair<string, string>))
        {
            return new KeyValuePair<string, string>("key", "value");
        }

        if (type == typeof(TelemetryEventArgs))
        {
            return new TelemetryEventArgs("eventName", new Dictionary<string, object> { ["key"] = 1 });
        }

        if (type == typeof(CancelRequestArgs))
        {
            return new CancelRequestArgs(1);
        }

        if (type == typeof(LogEventArgs))
        {
            return new LogEventArgs(new Logging.ServerLogMessage(Logging.LogLevel.Warning, "Warning error"));
        }

        if (type == typeof(TestNode))
        {
            return GetSampleTestNode();
        }

        if (type == typeof(TestNodeStateChangedEventArgs))
        {
            return new TestNodeStateChangedEventArgs(Guid.Empty, null);
        }

        if (type == typeof(TestNodeUpdateMessage))
        {
            return new TestNodeUpdateMessage(
                default,
                GetSampleTestNode(),
                new TestNodeUid("parent-uid"));
        }

        if (type == typeof(RunResponseArgs))
        {
            return new RunResponseArgs([]);
        }

        if (type == typeof(DiscoverResponseArgs))
        {
            return new DiscoverResponseArgs();
        }

        if (type == typeof(Artifact))
        {
            return new Artifact("Uri", "Producer", "Type", "DisplayName", "Description");
        }

        if (type == typeof(TestsAttachments))
        {
            return new TestsAttachments([new("Uri", "Producer", "Type", "DisplayName", "Description")]);
        }

        if (type == typeof(RunTestAttachment))
        {
            return new RunTestAttachment("Uri", "Producer", "Type", "DisplayName", "Description");
        }

        if (type == typeof(ServerTestingCapabilities))
        {
            return new ServerTestingCapabilities(true, true, true, true, true);
        }

        if (type == typeof(ServerCapabilities))
        {
            return new ServerCapabilities(new ServerTestingCapabilities(true, true, true, true, true));
        }

        if (type == typeof(ServerInfo))
        {
            return new ServerInfo("ServerInfo", "Version");
        }

        if (type == typeof(InitializeResponseArgs))
        {
            return new InitializeResponseArgs(
                1,
                new ServerInfo("ServerInfoName", "Version"),
                new ServerCapabilities(new ServerTestingCapabilities(true, true, true, true, true)))
            {
                ProtocolVersion = JsonRpcProtocolVersions.Current,
            };
        }

        if (type == typeof(ErrorMessage))
        {
            return new ErrorMessage(1, 2, "This is error", null);
        }

        if (type == typeof(NotificationMessage))
        {
            return new NotificationMessage("testing/discoverTests", null);
        }

        if (type == typeof(ResponseMessage))
        {
            return new ResponseMessage(1, null);
        }

        if (type == typeof(RequestMessage))
        {
            return new RequestMessage(1, "testing/discoverTests", null);
        }

        if (type == typeof(DiscoverRequestArgs))
        {
            return new DiscoverRequestArgs(
                Guid.Empty,
                [
                    new()
                    {
                        Uid = new TestNodeUid("UnitTest1.TestMethod1"),
                        DisplayName = "test1",
                        Properties = new PropertyBag(new TestFileLocationProperty("filePath", new LinePositionSpan(new(1, 0), new(2, 0)))),
                    },
                ],
                null);
        }

        if (type == typeof(RunRequestArgs))
        {
            return new RunRequestArgs(
                Guid.Empty,
                [
                    new()
                    {
                        Uid = new TestNodeUid("UnitTest1.TestMethod1"),
                        DisplayName = "test1",
                        Properties = new PropertyBag(new TestFileLocationProperty("filePath", new LinePositionSpan(new(1, 0), new(2, 0)))),
                    },
                ],
                null);
        }

        // Last resort, try to create an instance of the type
        return type == typeof(object)
            ? new object()
            : throw new NotImplementedException($"Test for type not implemented '{type}'");

        static TestNode GetSampleTestNode()
        {
            // This should be kept in sync with the serialization code inside SerializerUtilities.cs and Json.cs
            TestNode testNode = new()
            {
                DisplayName = "DisplayName",
                Uid = new TestNodeUid("uid"),
            };

            testNode.Properties.Add(new SerializableKeyValuePairStringProperty("key", "value"));
            testNode.Properties.Add(new TestFileLocationProperty("filePath", new LinePositionSpan(new(1, 0), new(2, 0))));
            testNode.Properties.Add(new TestMethodIdentifierProperty("assemblyFullName", "namespace", "typeName", "methodName", 0, ["param1", "param2"], "returnTypeFullName"));
            testNode.Properties.Add(new TimingProperty(new TimingInfo(new DateTimeOffset(2023, 01, 01, 01, 01, 01, TimeSpan.Zero), new DateTimeOffset(2023, 01, 01, 01, 01, 01, TimeSpan.Zero), TimeSpan.Zero)));
            testNode.Properties.Add(new FailedTestNodeStateProperty(new InvalidOperationException("sample")));
            testNode.Properties.Add(new StandardOutputProperty("textProperty"));
            testNode.Properties.Add(new StandardErrorProperty("textProperty2"));
            testNode.Properties.Add(new TestMetadataProperty("testmetadata-key", "testmetadata-value"));

            return testNode;
        }
    }

    private static TestNodeUpdateMessage CreateTestNodeUpdate(string uid)
        => new(
            default,
            new TestNode
            {
                Uid = new TestNodeUid(uid),
                DisplayName = uid,
            });

    private object Deserialize(Type type, string instanceSerialized)
        => true switch
        {
            _ when type == typeof(ErrorMessage) => Deserialize<ErrorMessage>(instanceSerialized)!,
            _ when type == typeof(InitializeResponseArgs) => Deserialize<InitializeResponseArgs>(instanceSerialized)!,
            _ when type == typeof(ServerInfo) => Deserialize<ServerInfo>(instanceSerialized)!,
            _ when type == typeof(CancelRequestArgs) => Deserialize<CancelRequestArgs>(instanceSerialized)!,
            _ when type == typeof(TestNode) => Deserialize<TestNode>(instanceSerialized)!,
            _ when type == typeof(DiscoverRequestArgs) => Deserialize<DiscoverRequestArgs>(instanceSerialized)!,
            _ when type == typeof(RunRequestArgs) => Deserialize<RunRequestArgs>(instanceSerialized)!,
            _ when type == typeof(ServerCapabilities) => Deserialize<ServerCapabilities>(instanceSerialized)!,
            _ => throw new NotImplementedException($"Deserializer for type not implemented '{type}'"),
        };

    private static string EscapeJsonString(string value)
    {
        string escapedValue = value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n");

#if NETCOREAPP
        escapedValue = escapedValue
            .Replace("+", "\\u002B")
            .Replace(">", "\\u003E");
#endif

        return escapedValue;
    }

    private sealed class FixedStackTraceException : Exception
    {
        private readonly string _stackTrace;

        public FixedStackTraceException(string message, string stackTrace, Exception? innerException = null)
            : base(message, innerException)
            => _stackTrace = stackTrace;

        public override string StackTrace => _stackTrace;
    }
}

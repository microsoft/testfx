// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Xml.Linq;

using Microsoft.Build.Framework;

using Moq;

using TaskItem = Microsoft.Build.Utilities.TaskItem;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class CompatibilityPolyfillTests
{
    // The polyfills are stateless; keep one assembly alive until all parallel cases have finished.
    private static CompatibilityAssembly? s_compatibilityAssembly;

    public TestContext TestContext { get; set; } = null!;

    [ClassInitialize]
    public static void InitializeCompatibilityAssembly(TestContext _)
        => s_compatibilityAssembly = new();

    [ClassCleanup]
    public static void CleanupCompatibilityAssembly()
    {
        s_compatibilityAssembly?.Dispose();
        s_compatibilityAssembly = null;
    }

    [TestMethod]
    public void NetstandardTask_CreatesCurrentUserOnlyPipe()
    {
        using CompatibilityAssembly assembly = new();
        Type server = assembly.GetRequiredType("Microsoft.Testing.Platform.IPC.NamedPipeServer");
        MethodInfo create = server.GetMethod("CreateServerStream", BindingFlags.Static | BindingFlags.NonPublic)!;

        using var stream = (NamedPipeServerStream)Invoke(create, null, Guid.NewGuid().ToString("N"), 1, null)!;

        PropertyInfo currentUserOnly = typeof(PipeStream).GetProperty("IsCurrentUserOnly", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.IsTrue((bool)currentUserOnly.GetValue(stream)!, "The netstandard task must enable the hosting runtime's same-user check.");
    }

    [TestMethod]
    // TimeoutHelper reads its environment setting once per loaded copy. The zero timeout is applied only while this
    // test's private copy initializes; running alone prevents any other copy from initializing during that window.
    [DoNotParallelize]
    public async Task NetstandardTask_BlockedHandlerTimeoutClosesLogAndRejectsLateModuleInfo()
    {
        var operationLimit = TimeSpan.FromSeconds(30);
        using CompatibilityAssembly assembly = new();
        Type timeoutHelper = assembly.GetRequiredType("Microsoft.Testing.Platform.Helpers.TimeoutHelper");
        const string HangTimeoutVariable = "TESTINGPLATFORM_DEFAULT_HANG_TIMEOUT";
        string? previousHangTimeout = Environment.GetEnvironmentVariable(HangTimeoutVariable);
        Environment.SetEnvironmentVariable(HangTimeoutVariable, "0s");
        try
        {
            RuntimeHelpers.RunClassConstructor(timeoutHelper.TypeHandle);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HangTimeoutVariable, previousHangTimeout);
        }

        Assert.AreEqual(TimeSpan.Zero, timeoutHelper.GetProperty("DefaultHangTimeSpanTimeout")!.GetValue(null));

        Type taskType = assembly.GetRequiredType("Microsoft.Testing.Platform.MSBuild.InvokeTestingPlatformTask");
        using var task = (IDisposable)Activator.CreateInstance(taskType)!;
        const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        TaskCompletionSource connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool handlerReleased = false;
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>())).Callback<BuildMessageEventArgs>(message =>
        {
            // This runs inside the server's request handler, where an exception before shutdown makes NamedPipeServer
            // call FailFast and terminate the test host. Never throw here: record the outcome and assert it after the
            // server loop has been joined.
            if (message.Message?.StartsWith("Client connected to", StringComparison.Ordinal) == true)
            {
                connected.TrySetResult();
            }
            else if (message.Message?.StartsWith("Passed!", StringComparison.Ordinal) == true)
            {
                entered.TrySetResult();
                Volatile.Write(ref handlerReleased, release.Task.Wait(operationLimit, CancellationToken.None));
            }
        });
        taskType.GetProperty("BuildEngine")!.SetValue(task, engine.Object);
        taskType.GetProperty("TargetPath")!.SetValue(task, new TaskItem("apphost.exe"));
        taskType.GetProperty("TargetFramework")!.SetValue(task, new TaskItem("net10.0"));
        taskType.GetProperty("TestArchitecture")!.SetValue(task, new TaskItem("x64"));
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Task? serverLoop = null;
        Task? connectionLoop = null;
        Task? queuedWrite = null;
        StreamWriter? writer = null;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        cancellation.CancelAfter(operationLimit);
        object pipeDescription = taskType.GetField("_pipeNameDescription", PrivateInstance)!.GetValue(task)!;
        string pipeName = (string)pipeDescription.GetType().GetProperty("Name")!.GetValue(pipeDescription)!;
        using NamedPipeClientStream client = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            // Arrange the real fallback log without recording module info, so a queued ModuleInfoRequest
            // would create a new writer if the server dispatched it after task disposal.
            Assert.IsTrue((bool)Invoke(taskType.GetMethod("TryInitializeOutputFile", PrivateInstance)!, task, directory)!);
            writer = (StreamWriter)taskType.GetField("_outputFileStream", PrivateInstance)!.GetValue(task)!;
            writer.WriteLine("before shutdown");
            string logPath = Assert.ContainsSingle(Directory.GetFiles(directory));
            Invoke(taskType.GetMethod("ProcessStarted", PrivateInstance)!, task);
            connectionLoop = (Task)taskType.GetField("_connectionLoopTask", PrivateInstance)!.GetValue(task)!;
            await client.ConnectAsync(cancellation.Token);
            await connected.Task.WaitAsync(operationLimit, cancellation.Token);
            var connections = (List<IDisposable>)taskType.GetField("_connections", PrivateInstance)!.GetValue(task)!;
            IDisposable server = Assert.ContainsSingle(connections);
            serverLoop = (Task)server.GetType().GetField("_loopTask", PrivateInstance)!.GetValue(server)!;

            byte[] summary;
            using (MemoryStream payload = new())
            {
                using BinaryWriter bytes = new(payload, Encoding.UTF8, leaveOpen: true);
                bytes.Write(3); // RunSummaryInfoRequest serializer ID.
                foreach (int count in new[] { 1, 0, 1, 0 })
                {
                    bytes.Write(count);
                }

                WriteString(bytes, "1s");
                bytes.Write(1); // AllowSkipped.
                summary = payload.ToArray();
            }

            await WriteFrameAsync(summary);
            await entered.Task.WaitAsync(operationLimit, cancellation.Token);
            byte[] lateFrame;
            using (MemoryStream payload = new())
            {
                using BinaryWriter bytes = new(payload, Encoding.UTF8, leaveOpen: true);
                bytes.Write(0); // Frame length, patched below.
                bytes.Write(1); // ModuleInfoRequest serializer ID.
                WriteString(bytes, "framework");
                WriteString(bytes, "x64");
                WriteString(bytes, Path.Combine(directory, "late"));
                lateFrame = payload.ToArray();
                BitConverter.GetBytes(lateFrame.Length - sizeof(int)).CopyTo(lateFrame, 0);
            }

            // Issue the whole frame as one write and prove the server can read it before teardown starts. A
            // zero-buffer Windows pipe keeps the write pending in the server's inbound queue until it is read, while
            // a Unix socket completes it into the server's receive buffer. Retain the write and join it in finally.
            queuedWrite = client.WriteAsync(lateFrame, cancellation.Token).AsTask();
            var serverStream = (PipeStream)server.GetType().GetField("_namedPipeServerStream", PrivateInstance)!.GetValue(server)!;
            await WaitUntilQueuedAsync(serverStream, lateFrame.Length);
            Assert.IsFalse(serverLoop.IsCompleted);
            Assert.IsNull(taskType.GetField("_moduleInfo", PrivateInstance)!.GetValue(task), "The late request must still be queued.");

            InvalidOperationException failure = Assert.ThrowsExactly<InvalidOperationException>(task.Dispose);
            Assert.AreEqual("Method 'InternalLoopAsync' did not exit successfully", failure.Message);
            Assert.IsFalse(serverLoop.IsCompleted, "Disposal must time out while the real request handler is blocked.");
            Assert.IsFalse(writer.BaseStream.CanWrite, "The log must close even when the real server times out.");
            release.SetResult();

            // Read before joining: a server that kept serving would block writing its reply into the zero-buffer pipe.
            // End of stream proves the connection was closed without a reply; -1 means it was left open.
            int responseBytes;
            try
            {
                responseBytes = await client.ReadAsync(new byte[1], TestContext.CancellationToken).AsTask().WaitAsync(operationLimit, TestContext.CancellationToken);
            }
            catch (IOException)
            {
                responseBytes = 0;
            }
            catch (TimeoutException)
            {
                // Neither a reply nor end of stream arrived: the server left the connection open.
                responseBytes = -1;
            }

            Assert.AreEqual(0, responseBytes, "The timed-out server must close the connection without answering the blocked or the queued request.");
            await serverLoop.WaitAsync(operationLimit, cancellation.Token);
            Assert.IsTrue(Volatile.Read(ref handlerReleased), "The blocked handler was not released.");
            Assert.IsNull(taskType.GetField("_moduleInfo", PrivateInstance)!.GetValue(task), "The queued request must not run after shutdown.");
            Assert.AreSame(writer, taskType.GetField("_outputFileStream", PrivateInstance)!.GetValue(task));
            Assert.IsFalse(Directory.Exists(Path.Combine(directory, "late")));
            Assert.AreEqual("before shutdown" + Environment.NewLine, File.ReadAllText(logPath, Encoding.Unicode));
        }
        finally
        {
            // Joining is bounded by operationLimit and must not depend on test cancellation, so the server worker is
            // always released and awaited before the assembly load context goes away.
            release.TrySetResult();
            client.Dispose();
            task.Dispose();
            if (serverLoop is not null)
            {
                await serverLoop.WaitAsync(operationLimit, CancellationToken.None);
            }

            if (connectionLoop is not null)
            {
                await connectionLoop.WaitAsync(operationLimit, CancellationToken.None);
            }

            if (queuedWrite is not null)
            {
                try
                {
                    await queuedWrite.WaitAsync(operationLimit, CancellationToken.None);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
                {
                    // Closing the server/client interrupts the pending late request.
                }
            }

            writer?.Dispose();
            Directory.Delete(directory, recursive: true);
        }

        async Task WriteFrameAsync(byte[] payload)
        {
            await client.WriteAsync(BitConverter.GetBytes(payload.Length), cancellation.Token);
            await client.WriteAsync(payload, cancellation.Token);
            await client.FlushAsync(cancellation.Token);
        }

        async Task WaitUntilQueuedAsync(PipeStream serverStream, int length)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                await queuedWrite!.WaitAsync(operationLimit, cancellation.Token);
                return;
            }

            while (true)
            {
                Assert.IsTrue(
                    PeekNamedPipe(serverStream.SafePipeHandle, 0, 0, 0, out uint available, 0),
                    $"PeekNamedPipe failed with {Marshal.GetLastWin32Error()}.");
                if (available >= length)
                {
                    return;
                }

                await Task.Delay(10, cancellation.Token);
            }
        }

        static void WriteString(BinaryWriter writer, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool PeekNamedPipe(SafeHandle pipe, nint buffer, uint bufferSize, nint bytesRead, out uint totalBytesAvailable, nint bytesLeftThisMessage);

    [TestMethod]
    [DataRow(0, false, 0, 0, "0")]
    [DataRow(0, true, 0, 0, "^0")]
    [DataRow(0, true, 10, 10, "^0")]
    [DataRow(3, false, 10, 3, "3")]
    [DataRow(3, true, 10, 7, "^3")]
    [DataRow(10, true, 10, 0, "^10")]
    [DataRow(11, true, 10, -1, "^11")]
    [DataRow(11, false, 10, 11, "11")]
    public void Index_OffsetsAndFormatting_PreserveOrigin(int value, bool fromEnd, int length, int expectedOffset, string expectedText)
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType("System.Index");
        object index = CreateIndex(type, value, fromEnd);
        object equal = CreateIndex(type, value, fromEnd);
        object differentValue = CreateIndex(type, value + 1, fromEnd);
        object differentOrigin = CreateIndex(type, value, !fromEnd);

        Assert.AreEqual(value, type.GetProperty("Value")!.GetValue(index));
        Assert.AreEqual(fromEnd, type.GetProperty("IsFromEnd")!.GetValue(index));
        Assert.AreEqual(expectedOffset, Invoke(type.GetMethod("GetOffset")!, index, length));
        Assert.AreEqual(expectedText, index.ToString());
        Assert.IsTrue((bool)Invoke(type.GetMethod(nameof(Equals), [type])!, index, equal)!);
        Assert.IsTrue(index.Equals(equal));
        Assert.IsFalse(index.Equals(differentValue));
        Assert.IsFalse(index.Equals(differentOrigin));
        Assert.IsFalse(index.Equals(null));
        Assert.IsFalse(index.Equals(expectedText));
        Assert.AreEqual(index.GetHashCode(), equal.GetHashCode());
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(int.MinValue)]
    public void Index_NegativeValues_AreRejectedByConstructorAndFactories(int value)
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType("System.Index");
        Action[] create =
        [
            () => CreateIndex(type, value, false),
            () => CreateIndex(type, value, true),
            () => Invoke(type.GetMethod("FromStart")!, null, value),
            () => Invoke(type.GetMethod("FromEnd")!, null, value),
        ];
        foreach (Action action in create)
        {
            ArgumentOutOfRangeException exception = Assert.ThrowsExactly<ArgumentOutOfRangeException>(action);
            Assert.AreEqual("value", exception.ParamName);
        }
    }

    [TestMethod]
    public void Index_FactoriesAndConversion_PreserveStartAndEndSemantics()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType("System.Index");
        object start = type.GetProperty("Start")!.GetValue(null)!;
        object end = type.GetProperty("End")!.GetValue(null)!;
        object fromStart = Invoke(type.GetMethod("FromStart")!, null, 3)!;
        object fromEnd = Invoke(type.GetMethod("FromEnd")!, null, 3)!;
        object converted = Invoke(type.GetMethod("op_Implicit")!, null, 3)!;

        Assert.AreEqual(0, Invoke(type.GetMethod("GetOffset")!, start, 10));
        Assert.AreEqual(10, Invoke(type.GetMethod("GetOffset")!, end, 10));
        Assert.AreEqual(3, Invoke(type.GetMethod("GetOffset")!, fromStart, 10));
        Assert.AreEqual(7, Invoke(type.GetMethod("GetOffset")!, fromEnd, 10));
        Assert.IsTrue(converted.Equals(fromStart));
        Assert.IsFalse(converted.Equals(fromEnd));
    }

    [TestMethod]
    [DataRow(0, false, 0, true, 10, 0, 10)]
    [DataRow(0, false, 0, true, 0, 0, 0)]
    [DataRow(2, false, 7, false, 10, 2, 5)]
    [DataRow(2, false, 3, true, 10, 2, 5)]
    [DataRow(3, true, 0, true, 10, 7, 3)]
    [DataRow(10, false, 0, true, 10, 10, 0)]
    public void Range_OffsetsAndLength_RespectBothBounds(int start, bool startFromEnd, int end, bool endFromEnd, int length, int expectedOffset, int expectedLength)
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type indexType = assembly.GetRequiredType("System.Index");
        Type rangeType = assembly.GetRequiredType("System.Range");
        object startIndex = CreateIndex(indexType, start, startFromEnd);
        object endIndex = CreateIndex(indexType, end, endFromEnd);
        object range = Invoke(rangeType.GetConstructor([indexType, indexType])!, null, startIndex, endIndex)!;
        object equal = Invoke(rangeType.GetConstructor([indexType, indexType])!, null, CreateIndex(indexType, start, startFromEnd), CreateIndex(indexType, end, endFromEnd))!;
        object result = Invoke(rangeType.GetMethod("GetOffsetAndLength")!, range, length)!;

        Assert.AreEqual((expectedOffset, expectedLength), result);
        Assert.IsTrue((bool)Invoke(rangeType.GetMethod(nameof(Equals), [rangeType])!, range, equal)!);
        Assert.IsTrue(range.Equals(equal));
        Assert.AreEqual(range.GetHashCode(), equal.GetHashCode());
        Assert.IsFalse(range.Equals(null));
        Assert.IsFalse(range.Equals("not a range"));
    }

    [TestMethod]
    [DataRow(0, false, 11, false, 10)]
    [DataRow(8, false, 7, false, 10)]
    [DataRow(11, false, 0, true, 10)]
    [DataRow(11, true, 0, true, 10)]
    public void Range_OutOfBoundsOrReversed_ReportsLength(int start, bool startFromEnd, int end, bool endFromEnd, int length)
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type indexType = assembly.GetRequiredType("System.Index");
        Type rangeType = assembly.GetRequiredType("System.Range");
        object range = Invoke(rangeType.GetConstructor([indexType, indexType])!, null, CreateIndex(indexType, start, startFromEnd), CreateIndex(indexType, end, endFromEnd))!;

        ArgumentOutOfRangeException exception = Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => Invoke(rangeType.GetMethod("GetOffsetAndLength")!, range, length));

        Assert.AreEqual("length", exception.ParamName);
    }

    [TestMethod]
    public void Range_Factories_PreserveEndpointsAndValueEquality()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type indexType = assembly.GetRequiredType("System.Index");
        Type rangeType = assembly.GetRequiredType("System.Range");
        object startAt = Invoke(rangeType.GetMethod("StartAt")!, null, CreateIndex(indexType, 3, true))!;
        object endAt = Invoke(rangeType.GetMethod("EndAt")!, null, CreateIndex(indexType, 4, false))!;
        object all = rangeType.GetProperty("All")!.GetValue(null)!;

        Assert.AreEqual((7, 3), Invoke(rangeType.GetMethod("GetOffsetAndLength")!, startAt, 10));
        Assert.AreEqual((0, 4), Invoke(rangeType.GetMethod("GetOffsetAndLength")!, endAt, 10));
        Assert.AreEqual((0, 10), Invoke(rangeType.GetMethod("GetOffsetAndLength")!, all, 10));
        Assert.AreEqual("^3..^0", startAt.ToString());
        Assert.AreEqual("0..4", endAt.ToString());
        Assert.AreEqual("0..^0", all.ToString());
        Assert.IsFalse(startAt.Equals(endAt));
        Assert.IsFalse(endAt.Equals(all));
    }

    [TestMethod]
    public void BackwardCompatibility_ContainsAndAppendJoin_PreserveLegacyContracts()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType("Polyfills.Polyfill");
        MethodInfo containsCharacter = type.GetMethod("Contains", [typeof(string), typeof(char)])!;
        MethodInfo containsText = type.GetMethod("Contains", [typeof(string), typeof(string), typeof(StringComparison)])!;

        Assert.IsTrue((bool)Invoke(containsCharacter, null, "Alpha Beta", 'B')!);
        Assert.IsFalse((bool)Invoke(containsCharacter, null, "Alpha Beta", 'Z')!);
        Assert.IsTrue((bool)Invoke(containsText, null, "Alpha Beta", "ALPHA", StringComparison.OrdinalIgnoreCase)!);
        Assert.IsFalse((bool)Invoke(containsText, null, "Alpha Beta", "ALPHA", StringComparison.Ordinal)!);
        Assert.IsTrue((bool)Invoke(containsText, null, "Alpha Beta", string.Empty, StringComparison.Ordinal)!);

        StringBuilder strings = new("prefix:");
        MethodInfo appendStrings = type.GetMethods().Single(method => method.Name == "AppendJoin" && !method.IsGenericMethod && method.GetParameters().Length == 3);
        string[] values = ["left", string.Empty, "right"];
        Assert.AreSame(strings, Invoke(appendStrings, null, strings, ":", values));
        Assert.AreEqual("prefix:left::right", strings.ToString());

        StringBuilder numbers = new("prefix:");
        MethodInfo appendNumbers = type.GetMethods().Single(method => method.Name == "AppendJoin" && method.IsGenericMethodDefinition && method.GetParameters().Length == 3).MakeGenericMethod(typeof(int));
        int[] numberValues = [2, 0, -1];
        Assert.AreSame(numbers, Invoke(appendNumbers, null, numbers, "/", numberValues));
        Assert.AreEqual("prefix:2/0/-1", numbers.ToString());
    }

    [TestMethod]
    public void BackwardCompatibility_Deconstruct_PreservesBothComponents()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType("Polyfills.Polyfill");
        MethodInfo deconstruct = type.GetMethods().Single(method => method.Name == "Deconstruct" && method.IsGenericMethodDefinition).MakeGenericMethod(typeof(string), typeof(int));
        object?[] arguments = [new KeyValuePair<string, int>("answer", 42), null, null];

        Invoke(deconstruct, null, arguments);

        Assert.AreEqual("answer", arguments[1]);
        Assert.AreEqual(42, arguments[2]);
    }

    [TestMethod]
    public async Task BackwardCompatibility_CopyToAsync_TransfersFromCurrentPositionAndHonorsCancellation()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        MethodInfo copy = assembly.GetRequiredType("Polyfills.Polyfill").GetMethod("CopyToAsync", [typeof(Stream), typeof(Stream), typeof(CancellationToken)])!;
        using MemoryStream source = new([0, 255, 1, 13, 10, 128], writable: false);
        source.Position = 2;
        using MemoryStream destination = new();

        await (Task)Invoke(copy, null, source, destination, CancellationToken.None)!;

        Assert.AreSequenceEqual<byte>([1, 13, 10, 128], destination.ToArray());
        Assert.AreEqual(6L, source.Position);
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        using MemoryStream untouched = new([42, 43]);
        await Assert.ThrowsAsync<OperationCanceledException>(() => (Task)Invoke(copy, null, source, untouched, cancellation.Token)!);
        Assert.AreSequenceEqual<byte>([42, 43], untouched.ToArray());
    }

    [TestMethod]
    public async Task BackwardCompatibility_SaveAsync_PreservesXmlAndHonorsCancellation()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        MethodInfo save = assembly.GetRequiredType("Polyfills.Polyfill").GetMethod("SaveAsync", [typeof(XDocument), typeof(Stream), typeof(SaveOptions), typeof(CancellationToken)])!;
        var document = XDocument.Parse("<root><item id=\"7\">value</item></root>");
        using MemoryStream destination = new();

        await (Task)Invoke(save, null, document, destination, SaveOptions.DisableFormatting, CancellationToken.None)!;

        Assert.AreEqual(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><root><item id=\"7\">value</item></root>",
            Encoding.UTF8.GetString(destination.ToArray()).TrimStart('\uFEFF'));
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        using MemoryStream untouched = new();
        Assert.ThrowsExactly<OperationCanceledException>(() => Invoke(save, null, document, untouched, SaveOptions.DisableFormatting, cancellation.Token));
        Assert.AreEqual(0L, untouched.Length);
    }

    [TestMethod]
    [DataRow("System.Runtime.CompilerServices.CallerArgumentExpressionAttribute", "ParameterName", "argument", true)]
    [DataRow("System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute", "FeatureName", "RequiredMembers", false)]
    [DataRow("System.Diagnostics.CodeAnalysis.ExperimentalAttribute", "DiagnosticId", "TEST001", false)]
    [DataRow("System.Diagnostics.CodeAnalysis.NotNullIfNotNullAttribute", "ParameterName", "result", false)]
    public void CompatibilityAttributes_StringPayloads_PreserveCompilerMetadata(string fullName, string propertyName, string payload, bool inherited)
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType(fullName);
        object attribute = Invoke(type.GetConstructor([typeof(string)])!, null, payload)!;
        AttributeUsageAttribute usage = type.GetCustomAttribute<AttributeUsageAttribute>()!;

        Assert.AreEqual(payload, type.GetProperty(propertyName)!.GetValue(attribute));
        Assert.IsTrue(typeof(Attribute).IsAssignableFrom(type));
        Assert.AreEqual(inherited, usage.Inherited);
        Assert.IsTrue(type.IsSealed);
        if (fullName.EndsWith("CompilerFeatureRequiredAttribute", StringComparison.Ordinal))
        {
            Assert.AreEqual("RefStructs", type.GetField("RefStructs")!.GetRawConstantValue());
            Assert.AreEqual("RequiredMembers", type.GetField("RequiredMembers")!.GetRawConstantValue());
            Assert.IsFalse((bool)type.GetProperty("IsOptional")!.GetValue(attribute)!);
            type.GetProperty("IsOptional")!.SetValue(attribute, true);
            Assert.IsTrue((bool)type.GetProperty("IsOptional")!.GetValue(attribute)!);
            Assert.IsTrue(usage.AllowMultiple);
        }
        else if (fullName.EndsWith("ExperimentalAttribute", StringComparison.Ordinal))
        {
            Assert.IsNull(type.GetProperty("UrlFormat")!.GetValue(attribute));
            type.GetProperty("UrlFormat")!.SetValue(attribute, "docs/{0}");
            Assert.AreEqual("docs/{0}", type.GetProperty("UrlFormat")!.GetValue(attribute));
        }
    }

    [TestMethod]
    [DataRow("System.Diagnostics.CodeAnalysis.MaybeNullWhenAttribute", "ReturnValue", false)]
    [DataRow("System.Diagnostics.CodeAnalysis.MaybeNullWhenAttribute", "ReturnValue", true)]
    [DataRow("System.Diagnostics.CodeAnalysis.NotNullWhenAttribute", "ReturnValue", false)]
    [DataRow("System.Diagnostics.CodeAnalysis.NotNullWhenAttribute", "ReturnValue", true)]
    [DataRow("System.Diagnostics.CodeAnalysis.DoesNotReturnIfAttribute", "ParameterValue", false)]
    [DataRow("System.Diagnostics.CodeAnalysis.DoesNotReturnIfAttribute", "ParameterValue", true)]
    public void CompatibilityAttributes_ConditionalNullability_PreservesBothBooleanStates(string fullName, string propertyName, bool condition)
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType(fullName);
        object attribute = Invoke(type.GetConstructor([typeof(bool)])!, null, condition)!;
        AttributeUsageAttribute usage = type.GetCustomAttribute<AttributeUsageAttribute>()!;

        Assert.AreEqual(condition, type.GetProperty(propertyName)!.GetValue(attribute));
        Assert.AreEqual(AttributeTargets.Parameter, usage.ValidOn);
        Assert.IsFalse(usage.Inherited);
    }

    [TestMethod]
    public void CompatibilityAttributes_MemberLists_PreserveOverloadsAndConditions()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type memberType = assembly.GetRequiredType("System.Diagnostics.CodeAnalysis.MemberNotNullAttribute");
        object single = Invoke(memberType.GetConstructor([typeof(string)])!, null, "_first")!;
        string[] names = ["_first", "_second"];
        object multiple = Invoke(memberType.GetConstructor([typeof(string[])])!, null, (object)names)!;

        Assert.AreSequenceEqual<string>(["_first"], (string[])memberType.GetProperty("Members")!.GetValue(single)!);
        Assert.AreSequenceEqual<string>(["_first", "_second"], (string[])memberType.GetProperty("Members")!.GetValue(multiple)!);
        Type conditionalType = assembly.GetRequiredType("System.Diagnostics.CodeAnalysis.MemberNotNullWhenAttribute");
        foreach (bool condition in new[] { false, true })
        {
            object conditionalSingle = Invoke(conditionalType.GetConstructor([typeof(bool), typeof(string)])!, null, condition, "_first")!;
            object conditionalMultiple = Invoke(conditionalType.GetConstructor([typeof(bool), typeof(string[])])!, null, condition, names)!;
            Assert.AreEqual(condition, conditionalType.GetProperty("ReturnValue")!.GetValue(conditionalSingle));
            Assert.AreEqual(condition, conditionalType.GetProperty("ReturnValue")!.GetValue(conditionalMultiple));
            Assert.AreSequenceEqual<string>(["_first"], (string[])conditionalType.GetProperty("Members")!.GetValue(conditionalSingle)!);
            Assert.AreSequenceEqual<string>(["_first", "_second"], (string[])conditionalType.GetProperty("Members")!.GetValue(conditionalMultiple)!);
        }
    }

    [TestMethod]
    public void CompatibilityAttributes_InterpolatedArgumentsAndPriority_PreserveBindingInputs()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type argumentType = assembly.GetRequiredType("System.Runtime.CompilerServices.InterpolatedStringHandlerArgumentAttribute");
        object single = Invoke(argumentType.GetConstructor([typeof(string)])!, null, "receiver")!;
        string[] arguments = ["receiver", "provider"];
        object multiple = Invoke(argumentType.GetConstructor([typeof(string[])])!, null, (object)arguments)!;
        Assert.AreSequenceEqual<string>(["receiver"], (string[])argumentType.GetProperty("Arguments")!.GetValue(single)!);
        Assert.AreSequenceEqual<string>(["receiver", "provider"], (string[])argumentType.GetProperty("Arguments")!.GetValue(multiple)!);

        Type marker = assembly.GetRequiredType("System.Runtime.CompilerServices.InterpolatedStringHandlerAttribute");
        Assert.IsInstanceOfType<Attribute>(Activator.CreateInstance(marker));
        Assert.AreEqual(AttributeTargets.Class | AttributeTargets.Struct, marker.GetCustomAttribute<AttributeUsageAttribute>()!.ValidOn);
        Type priorityType = assembly.GetRequiredType("System.Runtime.CompilerServices.OverloadResolutionPriorityAttribute");
        object priority = Invoke(priorityType.GetConstructor([typeof(int)])!, null, -7)!;
        Assert.AreEqual(-7, priorityType.GetProperty("Priority")!.GetValue(priority));
    }

    [TestMethod]
    [DataRow("TargetPlatformAttribute")]
    [DataRow("SupportedOSPlatformAttribute")]
    [DataRow("UnsupportedOSPlatformAttribute")]
    [DataRow("ObsoletedOSPlatformAttribute")]
    [DataRow("SupportedOSPlatformGuardAttribute")]
    [DataRow("UnsupportedOSPlatformGuardAttribute")]
    public void CompatibilityAttributes_PlatformAnnotations_PreserveVersionAndOptionalMessage(string name)
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType($"System.Runtime.Versioning.{name}");
        object attribute = Invoke(type.GetConstructor([typeof(string)])!, null, "windows10.0.19041.0")!;
        Assert.AreEqual("windows10.0.19041.0", type.GetProperty("PlatformName")!.GetValue(attribute));
        Assert.IsFalse(type.GetCustomAttribute<AttributeUsageAttribute>()!.Inherited);
        ConstructorInfo? withMessage = type.GetConstructor([typeof(string), typeof(string)]);
        if (withMessage is not null)
        {
            object explained = Invoke(withMessage, null, "linux6.0", "not available")!;
            Assert.AreEqual("linux6.0", type.GetProperty("PlatformName")!.GetValue(explained));
            Assert.AreEqual("not available", type.GetProperty("Message")!.GetValue(explained));
            Assert.IsNull(type.GetProperty("Message")!.GetValue(attribute));
        }

        PropertyInfo? url = type.GetProperty("Url");
        if (url is not null)
        {
            Assert.IsNull(url.GetValue(attribute));
            url.SetValue(attribute, "docs/platform");
            Assert.AreEqual("docs/platform", url.GetValue(attribute));
        }
    }

    [TestMethod]
    public void CompatibilityAttributes_SuppressionAndDynamicMembers_PreserveAllMetadata()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type suppressionType = assembly.GetRequiredType("System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute");
        object suppression = Invoke(suppressionType.GetConstructor([typeof(string), typeof(string)])!, null, "Trimming", "IL2026")!;
        Assert.AreEqual("Trimming", suppressionType.GetProperty("Category")!.GetValue(suppression));
        Assert.AreEqual("IL2026", suppressionType.GetProperty("CheckId")!.GetValue(suppression));
        foreach (string property in new[] { "Scope", "Target", "MessageId", "Justification" })
        {
            PropertyInfo member = suppressionType.GetProperty(property)!;
            Assert.IsNull(member.GetValue(suppression));
            member.SetValue(suppression, property + "-value");
            Assert.AreEqual(property + "-value", member.GetValue(suppression));
        }

        Type flagsType = assembly.GetRequiredType("System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes");
        object flags = Enum.Parse(flagsType, "PublicMethods, PublicFields");
        Type dynamicType = assembly.GetRequiredType("System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembersAttribute");
        object dynamicMembers = Invoke(dynamicType.GetConstructor([flagsType])!, null, flags)!;
        Assert.AreEqual(40, Convert.ToInt32(dynamicType.GetProperty("MemberTypes")!.GetValue(dynamicMembers), CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public void CompatibilityException_PreservesMessagesAndInnerException()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType("System.Diagnostics.UnreachableException");
        var defaultException = (Exception)Invoke(type.GetConstructor(Type.EmptyTypes)!, null)!;
        var messageException = (Exception)Invoke(type.GetConstructor([typeof(string)])!, null, "custom unreachable")!;
        InvalidOperationException cause = new("original cause");
        var nestedException = (Exception)Invoke(type.GetConstructor([typeof(string), typeof(Exception)])!, null, "nested unreachable", cause)!;

        Assert.AreEqual("The program executed an instruction that was thought to be unreachable.", defaultException.Message);
        Assert.AreEqual("custom unreachable", messageException.Message);
        Assert.IsNull(messageException.InnerException);
        Assert.AreEqual("nested unreachable", nestedException.Message);
        Assert.AreSame(cause, nestedException.InnerException);
    }

    [TestMethod]
    public void OperatingSystemCompatibility_UsesActualRuntimePlatform()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType("Polyfills.Polyfill");
        foreach (string platform in new[] { "Wasi", "Android", "IOS", "TvOS", "Browser" })
        {
            MethodInfo method = type.GetMethod("Is" + platform)!;
            Assert.AreEqual(RuntimeInformation.IsOSPlatform(OSPlatform.Create(platform.ToUpperInvariant())), Invoke(method, null));
        }
    }

    [TestMethod]
    public void Ensure_NotEmpty_ValidatesNullEmptyAndNonemptyCollectionShapes()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        MethodInfo method = assembly.GetRequiredType("Polyfills.Ensure").GetMethods()
            .Single(candidate => candidate.Name == "NotEmpty" && candidate.IsGenericMethodDefinition)
            .MakeGenericMethod(typeof(int));
        List<int> genericValues = [7];
        IEnumerable<int>?[] accepted = [null, genericValues, new LegacyCollection([7]), new ReadOnlyCollection([7]), YieldValue()];
        foreach (IEnumerable<int>? values in accepted)
        {
            Invoke(method, null, values, "items");
        }

        List<int> emptyValues = [];
        IEnumerable<int>[] empty = [emptyValues, new LegacyCollection([]), new ReadOnlyCollection([]), YieldEmpty()];
        foreach (IEnumerable<int> values in empty)
        {
            ArgumentException exception = Assert.ThrowsExactly<ArgumentException>(() => Invoke(method, null, values, "items"));
            Assert.AreEqual("items", exception.ParamName);
            Assert.StartsWith("Argument cannot be empty.", exception.Message);
        }
    }

    [TestMethod]
    public void Ensure_StringGuards_PreserveInputAndDistinguishEmptyFromWhitespace()
    {
        CompatibilityAssembly assembly = s_compatibilityAssembly!;
        Type type = assembly.GetRequiredType("Polyfills.Ensure");
        MethodInfo notEmpty = type.GetMethod("NotEmpty", [typeof(string), typeof(string)])!;
        MethodInfo notNullOrWhitespace = type.GetMethod("NotNullOrWhiteSpace")!;
        Invoke(notEmpty, null, null, "text");
        Invoke(notEmpty, null, " ", "text");
        ArgumentException empty = Assert.ThrowsExactly<ArgumentException>(() => Invoke(notEmpty, null, string.Empty, "text"));
        Assert.AreEqual("text", empty.ParamName);
        ArgumentNullException missing = Assert.ThrowsExactly<ArgumentNullException>(() => Invoke(notNullOrWhitespace, null, null, "text"));
        Assert.AreEqual("text", missing.ParamName);
        foreach (string value in new[] { string.Empty, " \t " })
        {
            ArgumentException whitespace = Assert.ThrowsExactly<ArgumentException>(() => Invoke(notNullOrWhitespace, null, value, "text"));
            Assert.AreEqual("text", whitespace.ParamName);
        }

        Assert.AreEqual(" padded ", Invoke(notNullOrWhitespace, null, " padded ", "text"));
    }

    private static IEnumerable<int> YieldValue()
    {
        yield return 7;
    }

    private static IEnumerable<int> YieldEmpty()
    {
        yield break;
    }

    private static object CreateIndex(Type type, int value, bool fromEnd)
        => Invoke(type.GetConstructor([typeof(int), typeof(bool)])!, null, value, fromEnd)!;

    private static object? Invoke(MethodBase member, object? target, params object?[] arguments)
    {
        try
        {
            return member is ConstructorInfo constructor
                ? constructor.Invoke(arguments)
                : ((MethodInfo)member).Invoke(target, arguments);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private sealed class CompatibilityAssembly : IDisposable
    {
        private readonly AssemblyLoadContext _context = new(nameof(CompatibilityPolyfillTests), isCollectible: true);
        private readonly Assembly _assembly;

        public CompatibilityAssembly()
        {
            _assembly = _context.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "LegacyMSBuild", "Microsoft.Testing.Platform.MSBuild.dll"));
            Assert.AreEqual(".NETStandard,Version=v2.0", _assembly.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()!.FrameworkName);
        }

        public Type GetRequiredType(string fullName)
        {
            Type type = _assembly.GetType(fullName, throwOnError: true)!;
            Assert.AreSame(_assembly, type.Assembly, "Compatibility tests must not exercise a type forwarded to the host BCL.");
            return type;
        }

        public void Dispose() => _context.Unload();
    }

    private sealed class LegacyCollection(int[] values) : System.Collections.ICollection, IEnumerable<int>
    {
        public int Count => values.Length;

        public bool IsSynchronized => false;

        public object SyncRoot => this;

        public void CopyTo(Array array, int index) => values.CopyTo(array, index);

        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)values).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ReadOnlyCollection(int[] values) : IReadOnlyCollection<int>
    {
        public int Count => values.Length;

        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)values).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

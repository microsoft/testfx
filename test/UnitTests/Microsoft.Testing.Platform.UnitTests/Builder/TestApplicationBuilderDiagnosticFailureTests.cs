// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Text;

using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;

using Moq;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
[UnsupportedOSPlatform("browser")]
public sealed class TestApplicationBuilderDiagnosticFailureTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task BuildAsync_WhenDiagnosticWriteAndDisposeFail_PreservesConstructionExceptionAndBothDiagnosticFailures(bool invalidProgram)
    {
        Exception constructionException = invalidProgram
            ? new InvalidProgramException("Capabilities factory failure.")
            : new InvalidOperationException("Capabilities factory failure.");
        IOException writeException = new("Diagnostic write failure.");
        IOException disposeException = new("Diagnostic dispose failure.");
        TrackingUnhandledExceptionsHandler unhandledExceptionsHandler = new();
        BuildFailureStream stream = new("Test application build failed.", writeException);
        Mock<IFileStream> fileStream = new();
        fileStream.SetupGet(x => x.Name).Returns(Path.Combine("diagnostic", "startup.diag"));
        fileStream.SetupGet(x => x.Stream).Returns(stream);
        fileStream.Setup(x => x.Dispose()).Callback(() =>
        {
            unhandledExceptionsHandler.LoggerAtDispose = unhandledExceptionsHandler.Logger;
            throw disposeException;
        });
#if NETCOREAPP
        fileStream.Setup(x => x.DisposeAsync()).Returns(() =>
        {
            unhandledExceptionsHandler.LoggerAtDispose = unhandledExceptionsHandler.Logger;
            return new ValueTask(Task.FromException(disposeException));
        });
#endif

        Mock<IFileSystem> fileSystem = new();
        fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);
        Mock<IFileStreamFactory> fileStreamFactory = new();
        fileStreamFactory
            .Setup(x => x.Create(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
            .Returns(fileStream.Object);

        FileLoggerProvider fileLoggerProvider = new(
            new FileLoggerOptions("diagnostic", "startup", "startup.diag", syncFlush: true),
            LogLevel.Trace,
            true,
            new SystemClock(),
            new SystemTask(),
            Mock.Of<IConsole>(),
            fileSystem.Object,
            fileStreamFactory.Object);
        unhandledExceptionsHandler.SetLogger(fileLoggerProvider.CreateLogger(nameof(TestApplicationBuilder)));

        TestApplicationBuilder builder = new(
            new ApplicationLoggingState(LogLevel.Trace, CommandLineParseResult.Empty, fileLoggerProvider, isSynchronousWrite: true),
            DateTimeOffset.UtcNow,
            new TestApplicationOptions { EnableTelemetry = false },
            unhandledExceptionsHandler,
            [],
            []);
        builder.RegisterTestFramework(
            _ => throw constructionException,
            (_, _) => Mock.Of<ITestFramework>());

        Exception actualException = await Assert.ThrowsAsync<Exception>(() => builder.BuildAsync());

        Assert.AreSame(constructionException, actualException);
        Assert.Contains(nameof(TestApplicationBuilder), actualException.StackTrace ?? string.Empty);
        Assert.AreSame(writeException, actualException.Data["Microsoft.Testing.Platform.DiagnosticLogWriteFailure"]);
        Assert.AreSame(disposeException, actualException.Data["Microsoft.Testing.Platform.DiagnosticLogDisposeFailure"]);
        Assert.IsNull(unhandledExceptionsHandler.Logger);
        Assert.IsNull(unhandledExceptionsHandler.LoggerAtDispose);
#if NETCOREAPP
        fileStream.Verify(x => x.DisposeAsync(), Times.Once);
#else
        fileStream.Verify(x => x.Dispose(), Times.Once);
#endif
    }

    [TestMethod]
    public async Task BuildAsync_WhenFatalConstructionFailureOccurs_DoesNotWriteOrDisposeDiagnosticProvider()
    {
        AccessViolationException constructionException = new("Fatal capabilities factory failure.");
        TrackingUnhandledExceptionsHandler unhandledExceptionsHandler = new();
        BuildFailureStream stream = new("Test application build failed.", new IOException("Diagnostic write failure."));
        Mock<IFileStream> fileStream = new();
        fileStream.SetupGet(x => x.Name).Returns(Path.Combine("diagnostic", "startup.diag"));
        fileStream.SetupGet(x => x.Stream).Returns(stream);
#if NETCOREAPP
        fileStream.Setup(x => x.DisposeAsync()).Returns(() =>
        {
            unhandledExceptionsHandler.LoggerAtDispose = unhandledExceptionsHandler.Logger;
            return ValueTask.CompletedTask;
        });
#else
        fileStream.Setup(x => x.Dispose()).Callback(() =>
            unhandledExceptionsHandler.LoggerAtDispose = unhandledExceptionsHandler.Logger);
#endif

        Mock<IFileSystem> fileSystem = new();
        fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);
        Mock<IFileStreamFactory> fileStreamFactory = new();
        fileStreamFactory
            .Setup(x => x.Create(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
            .Returns(fileStream.Object);

        FileLoggerProvider fileLoggerProvider = new(
            new FileLoggerOptions("diagnostic", "startup", "startup.diag", syncFlush: true),
            LogLevel.Trace,
            true,
            new SystemClock(),
            new SystemTask(),
            Mock.Of<IConsole>(),
            fileSystem.Object,
            fileStreamFactory.Object);
        ILogger logger = fileLoggerProvider.CreateLogger(nameof(TestApplicationBuilder));
        unhandledExceptionsHandler.SetLogger(logger);

        TestApplicationBuilder builder = new(
            new ApplicationLoggingState(LogLevel.Trace, CommandLineParseResult.Empty, fileLoggerProvider, isSynchronousWrite: true),
            DateTimeOffset.UtcNow,
            new TestApplicationOptions { EnableTelemetry = false },
            unhandledExceptionsHandler,
            [],
            []);
        builder.RegisterTestFramework(
            _ => throw constructionException,
            (_, _) => Mock.Of<ITestFramework>());

        try
        {
            AccessViolationException actualException = await Assert.ThrowsExactlyAsync<AccessViolationException>(() => builder.BuildAsync());

            Assert.AreSame(constructionException, actualException);
            Assert.AreSame(logger, unhandledExceptionsHandler.Logger);
#if NETCOREAPP
            fileStream.Verify(x => x.DisposeAsync(), Times.Never);
#else
            fileStream.Verify(x => x.Dispose(), Times.Never);
#endif
        }
        finally
        {
            await ((IAsyncCleanableExtension)builder).CleanupAsync();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task BuildAsync_WhenExceptionDataIsUnavailable_PreservesConstructionExceptionAndDisposesProvider(bool throwOnGet)
    {
        UnwritableDataException constructionException = new(throwOnGet);
        BuildFailureStream stream = new("Test application build failed.", new IOException("Diagnostic write failure."));
        Mock<IFileStream> fileStream = new();
        fileStream.SetupGet(x => x.Name).Returns(Path.Combine("diagnostic", "startup.diag"));
        fileStream.SetupGet(x => x.Stream).Returns(stream);
#if NETCOREAPP
        fileStream.Setup(x => x.DisposeAsync()).Returns(() => new ValueTask(Task.FromException(new IOException("Diagnostic dispose failure."))));
#else
        fileStream.Setup(x => x.Dispose()).Throws(new IOException("Diagnostic dispose failure."));
#endif
        Mock<IFileStreamFactory> factory = new();
        factory.Setup(x => x.Create(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
            .Returns(fileStream.Object);
        FileLoggerProvider provider = new(
            new FileLoggerOptions("diagnostic", "startup", "startup.diag", syncFlush: true),
            LogLevel.Trace, true, new SystemClock(), new SystemTask(), Mock.Of<IConsole>(),
            Mock.Of<IFileSystem>(), factory.Object);
        TrackingUnhandledExceptionsHandler handler = new();
        handler.SetLogger(provider.CreateLogger(nameof(TestApplicationBuilder)));
        TestApplicationBuilder builder = new(
            new ApplicationLoggingState(LogLevel.Trace, CommandLineParseResult.Empty, provider, isSynchronousWrite: true),
            DateTimeOffset.UtcNow, new TestApplicationOptions { EnableTelemetry = false }, handler, [], []);
        builder.RegisterTestFramework(_ => throw constructionException, (_, _) => Mock.Of<ITestFramework>());

        UnwritableDataException actual = await Assert.ThrowsExactlyAsync<UnwritableDataException>(() => builder.BuildAsync());

        Assert.AreSame(constructionException, actual);
#if NETCOREAPP
        fileStream.Verify(x => x.DisposeAsync(), Times.Once);
#else
        fileStream.Verify(x => x.Dispose(), Times.Once);
#endif
    }

    [TestMethod]
    public async Task BuildAsync_WhenAnotherProviderIsRegistered_PreservesItsUnhandledExceptionLogging()
    {
        MemoryStream otherStream = new();
        Mock<IFileStream> otherFile = new();
        otherFile.SetupGet(x => x.Name).Returns(Path.Combine("diagnostic", "other.diag"));
        otherFile.SetupGet(x => x.Stream).Returns(otherStream);
        Mock<IFileStreamFactory> otherFactory = new();
        otherFactory.Setup(x => x.Create(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
            .Returns(otherFile.Object);
        FileLoggerProvider otherProvider = new(
            new FileLoggerOptions("diagnostic", "other", "other.diag", syncFlush: true),
            LogLevel.Trace, true, new SystemClock(), new SystemTask(), Mock.Of<IConsole>(),
            Mock.Of<IFileSystem>(), otherFactory.Object);

        MemoryStream failedStream = new();
        Mock<IFileStream> failedFile = new();
        failedFile.SetupGet(x => x.Name).Returns(Path.Combine("diagnostic", "failed.diag"));
        failedFile.SetupGet(x => x.Stream).Returns(failedStream);
        Mock<IFileStreamFactory> failedFactory = new();
        failedFactory.Setup(x => x.Create(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
            .Returns(failedFile.Object);
        FileLoggerProvider failedProvider = new(
            new FileLoggerOptions("diagnostic", "failed", "failed.diag", syncFlush: true),
            LogLevel.Trace, true, new SystemClock(), new SystemTask(), Mock.Of<IConsole>(),
            Mock.Of<IFileSystem>(), failedFactory.Object);
        UnhandledExceptionHandler handler = new(Mock.Of<IEnvironment>(), Mock.Of<IConsole>());
        handler.SetLogger(failedProvider.CreateLogger(nameof(TestApplicationBuilder)));
        handler.SetLogger(otherProvider.CreateLogger(nameof(TestApplicationBuilder)));
        TestApplicationBuilder builder = new(
            new ApplicationLoggingState(LogLevel.Trace, CommandLineParseResult.Empty, failedProvider, isSynchronousWrite: true),
            DateTimeOffset.UtcNow, new TestApplicationOptions { EnableTelemetry = false }, handler, [], []);
        builder.RegisterTestFramework(_ => throw new InvalidOperationException("Construction failure."), (_, _) => Mock.Of<ITestFramework>());

        try
        {
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => builder.BuildAsync());
            MethodInfo callback = typeof(UnhandledExceptionHandler).GetMethod("OnCurrentDomainUnhandledException", BindingFlags.Instance | BindingFlags.NonPublic)!;
            callback.Invoke(handler, [handler, new UnhandledExceptionEventArgs(new InvalidOperationException("other-provider-marker"), true)]);

            Assert.Contains("other-provider-marker", Encoding.UTF8.GetString(otherStream.ToArray()));
        }
        finally
        {
            await DisposeHelper.DisposeAsync(otherProvider);
        }
    }

    private sealed class UnwritableDataException(bool throwOnGet) : Exception("Capabilities factory failure.")
    {
        private readonly IDictionary _data = new ReadOnlyDictionary<object, object>(new Dictionary<object, object>());

        public override IDictionary Data => throwOnGet ? throw new InvalidOperationException("Data is unavailable.") : _data;
    }

    private sealed class TrackingUnhandledExceptionsHandler : IUnhandledExceptionsHandler
    {
        public ILogger? Logger { get; private set; }

        public ILogger? LoggerAtDispose { get; set; }

        public void Subscribe()
        {
        }

        public void SetLogger(ILogger? logger)
            => Logger = logger;

        public void ClearLogger(FileLoggerProvider provider)
        {
            if (Logger is FileLoggerCategory logger && logger.IsFromProvider(provider))
            {
                Logger = null;
            }
        }
    }

    private sealed class BuildFailureStream(string diagnosticMessage, Exception writeException) : Stream
    {
        private readonly MemoryStream _captured = new();
        private bool _writeFailed;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => RecordWrite(buffer.AsSpan(offset, count));

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            try
            {
                RecordWrite(buffer.AsSpan(offset, count));
                return Task.CompletedTask;
            }
            catch (Exception exception)
            {
                return Task.FromException(exception);
            }
        }

#if NETCOREAPP
        public override void Write(ReadOnlySpan<byte> buffer)
            => RecordWrite(buffer);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                RecordWrite(buffer.Span);
                return ValueTask.CompletedTask;
            }
            catch (Exception exception)
            {
                return new ValueTask(Task.FromException(exception));
            }
        }

        public override ValueTask DisposeAsync()
            => base.DisposeAsync();
#endif

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _captured.Dispose();
            }

            base.Dispose(disposing);
        }

        private void RecordWrite(ReadOnlySpan<byte> bytes)
        {
            byte[] copy = bytes.ToArray();
            _captured.Write(copy, 0, copy.Length);

            if (!_writeFailed
                && Encoding.UTF8.GetString(_captured.ToArray()).Contains(diagnosticMessage, StringComparison.Ordinal))
            {
                _writeFailed = true;
                throw writeException;
            }
        }
    }
}

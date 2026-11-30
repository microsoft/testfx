// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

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
    public async Task BuildAsync_WhenDiagnosticWriteAndDisposeFail_PreservesConstructionExceptionAndBothDiagnosticFailures()
    {
        InvalidOperationException constructionException = new("Capabilities factory failure.");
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

        InvalidOperationException actualException = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => builder.BuildAsync());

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

    private sealed class TrackingUnhandledExceptionsHandler : IUnhandledExceptionsHandler
    {
        public ILogger? Logger { get; private set; }

        public ILogger? LoggerAtDispose { get; set; }

        public void Subscribe()
        {
        }

        public void SetLogger(ILogger? logger)
            => Logger = logger;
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

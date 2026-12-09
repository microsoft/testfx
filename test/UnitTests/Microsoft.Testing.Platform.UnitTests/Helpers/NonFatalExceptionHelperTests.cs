// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

using Microsoft.Testing.Platform.Helpers;

namespace Microsoft.Testing.Platform.UnitTests.Helpers;

[TestClass]
public sealed class NonFatalExceptionHelperTests
{
    [TestMethod]
    public void IsNonFatalException_ClassifiesEachFatalException()
    {
#if NETFRAMEWORK
        var threadAbort = (Exception)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ThreadAbortException));
#else
        var threadAbort = (Exception)RuntimeHelpers.GetUninitializedObject(typeof(ThreadAbortException));
#endif
        Exception[] fatalExceptions =
        [
            new OutOfMemoryException(),
            new StackOverflowException(),
            new AccessViolationException(),
            new AppDomainUnloadedException(),
            new BadImageFormatException(),
            new CannotUnloadAppDomainException(),
            new InvalidProgramException(),
            threadAbort,
        ];

        foreach (Exception exception in fatalExceptions)
        {
            Assert.IsFalse(NonFatalExceptionHelper.IsNonFatalException(exception), exception.GetType().Name);
            Assert.AreEqual(exception is InvalidProgramException, NonFatalExceptionHelper.IsNonFatalForBuilder(exception), exception.GetType().Name);
        }

        Assert.IsTrue(NonFatalExceptionHelper.IsNonFatalException(new InvalidOperationException()));
        Assert.IsTrue(NonFatalExceptionHelper.IsNonFatalForBuilder(new InvalidOperationException()));
    }

    [TestMethod]
    public void IsNonFatalException_ClassifiesFlattenedAggregates()
    {
        AggregateException empty = new();
        AggregateException nonFatal = new(new InvalidOperationException(), new AggregateException(new IOException()));
        AggregateException fatal = new(new InvalidOperationException(), new AggregateException(new OutOfMemoryException()));
        AggregateException invalidProgram = new(new InvalidOperationException(), new AggregateException(new InvalidProgramException()));

        Assert.IsTrue(NonFatalExceptionHelper.IsNonFatalException(empty));
        Assert.IsTrue(NonFatalExceptionHelper.IsNonFatalForBuilder(empty));
        Assert.IsTrue(NonFatalExceptionHelper.IsNonFatalException(nonFatal));
        Assert.IsTrue(NonFatalExceptionHelper.IsNonFatalForBuilder(nonFatal));
        Assert.IsFalse(NonFatalExceptionHelper.IsNonFatalException(fatal));
        Assert.IsFalse(NonFatalExceptionHelper.IsNonFatalForBuilder(fatal));
        Assert.IsFalse(NonFatalExceptionHelper.IsNonFatalException(invalidProgram));
        Assert.IsTrue(NonFatalExceptionHelper.IsNonFatalForBuilder(invalidProgram));
    }
}

// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

using Microsoft.Testing.Platform.Helpers;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class NonFatalExceptionFilterTests
{
    [TestMethod]
    public void Policies_ClassifyIndividualExceptions()
    {
        foreach ((Exception exception, bool basic, bool builder, bool strict) in GetExceptions())
        {
            string exceptionName = exception.GetType().Name;
            Assert.AreEqual(
                basic,
                NonFatalExceptionFilter.IsNonFatal(exception),
                $"{nameof(NonFatalExceptionFilter.IsNonFatal)}: {exceptionName}");
            Assert.AreEqual(
                builder,
                NonFatalExceptionFilter.IsNonFatalForBuilder(exception),
                $"{nameof(NonFatalExceptionFilter.IsNonFatalForBuilder)}: {exceptionName}");
            Assert.AreEqual(
                strict,
                NonFatalExceptionFilter.IsNonFatalForStatusReporting(exception),
                $"{nameof(NonFatalExceptionFilter.IsNonFatalForStatusReporting)}: {exceptionName}");
        }
    }

    [TestMethod]
    public void Policies_ClassifyNestedAggregates()
    {
        AggregateException emptyAggregate = new();
        AggregateException nestedAggregate = new(new InvalidOperationException(), new AggregateException(new Exception()));
        Assert.IsTrue(
            NonFatalExceptionFilter.IsNonFatal(emptyAggregate),
            $"{nameof(NonFatalExceptionFilter.IsNonFatal)}: empty AggregateException");
        Assert.IsTrue(
            NonFatalExceptionFilter.IsNonFatal(nestedAggregate),
            $"{nameof(NonFatalExceptionFilter.IsNonFatal)}: nested AggregateException");
        Assert.IsTrue(
            NonFatalExceptionFilter.IsNonFatalForBuilder(emptyAggregate),
            $"{nameof(NonFatalExceptionFilter.IsNonFatalForBuilder)}: empty AggregateException");
        Assert.IsTrue(
            NonFatalExceptionFilter.IsNonFatalForBuilder(nestedAggregate),
            $"{nameof(NonFatalExceptionFilter.IsNonFatalForBuilder)}: nested AggregateException");
        Assert.IsTrue(
            NonFatalExceptionFilter.IsNonFatalForStatusReporting(emptyAggregate),
            $"{nameof(NonFatalExceptionFilter.IsNonFatalForStatusReporting)}: empty AggregateException");
        Assert.IsTrue(
            NonFatalExceptionFilter.IsNonFatalForStatusReporting(nestedAggregate),
            $"{nameof(NonFatalExceptionFilter.IsNonFatalForStatusReporting)}: nested AggregateException");

        foreach ((Exception exception, bool basic, bool builder, bool strict) in GetExceptions())
        {
            AggregateException aggregate = new(new InvalidOperationException(), new AggregateException(new Exception(), exception));
            string exceptionName = $"nested {exception.GetType().Name}";
            Assert.AreEqual(
                basic,
                NonFatalExceptionFilter.IsNonFatal(aggregate),
                $"{nameof(NonFatalExceptionFilter.IsNonFatal)}: {exceptionName}");
            Assert.AreEqual(
                builder,
                NonFatalExceptionFilter.IsNonFatalForBuilder(aggregate),
                $"{nameof(NonFatalExceptionFilter.IsNonFatalForBuilder)}: {exceptionName}");
            Assert.AreEqual(
                strict,
                NonFatalExceptionFilter.IsNonFatalForStatusReporting(aggregate),
                $"{nameof(NonFatalExceptionFilter.IsNonFatalForStatusReporting)}: {exceptionName}");
        }
    }

    private static (Exception Exception, bool Basic, bool Builder, bool Strict)[] GetExceptions()
        =>
        [
            (new Exception(), true, true, true),
            (new OutOfMemoryException(), false, false, false),
            (new StackOverflowException(), false, false, false),
            (new AccessViolationException(), false, false, false),
            (new AppDomainUnloadedException(), false, false, false),
            (new BadImageFormatException(), false, false, false),
            (new CannotUnloadAppDomainException(), true, false, false),
            (new InvalidProgramException(), true, true, false),
            (CreateThreadAbortException(), true, false, false),
        ];

    private static ThreadAbortException CreateThreadAbortException()
#if NETFRAMEWORK
        => (ThreadAbortException)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ThreadAbortException));
#else
        => (ThreadAbortException)RuntimeHelpers.GetUninitializedObject(typeof(ThreadAbortException));
#endif
}

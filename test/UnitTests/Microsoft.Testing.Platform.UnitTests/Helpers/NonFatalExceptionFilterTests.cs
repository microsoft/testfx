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
        foreach ((string name, Func<Exception, bool> filter, int variant) in GetPolicies())
        {
            foreach ((Exception exception, bool basic, bool builder, bool strict) in GetExceptions())
            {
                bool expected = variant switch { 0 => basic, 1 => builder, _ => strict };
                Assert.AreEqual(expected, filter(exception), $"{name}: {exception.GetType().Name}");
            }
        }
    }

    [TestMethod]
    public void Policies_ClassifyNestedAggregates()
    {
        foreach ((string name, Func<Exception, bool> filter, int variant) in GetPolicies())
        {
            Assert.IsTrue(filter(new AggregateException()), name);
            Assert.IsTrue(filter(new AggregateException(new InvalidOperationException(), new AggregateException(new Exception()))), name);
            foreach ((Exception exception, bool basic, bool builder, bool strict) in GetExceptions())
            {
                bool expected = variant switch { 0 => basic, 1 => builder, _ => strict };
                AggregateException aggregate = new(new InvalidOperationException(), new AggregateException(new Exception(), exception));
                Assert.AreEqual(expected, filter(aggregate), $"{name}: nested {exception.GetType().Name}");
            }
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

    private static (string Name, Func<Exception, bool> Filter, int Variant)[] GetPolicies()
        =>
        [
            (nameof(NonFatalExceptionFilter.IsNonFatal), NonFatalExceptionFilter.IsNonFatal, 0),
            (nameof(NonFatalExceptionFilter.IsNonFatalForBuilder), NonFatalExceptionFilter.IsNonFatalForBuilder, 1),
            (nameof(NonFatalExceptionFilter.IsNonFatalForStatusReporting), NonFatalExceptionFilter.IsNonFatalForStatusReporting, 2),
        ];
}

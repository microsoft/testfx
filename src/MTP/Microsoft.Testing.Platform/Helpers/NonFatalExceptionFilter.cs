// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Helpers;

internal static class NonFatalExceptionFilter
{
    internal static bool IsNonFatal(Exception exception)
        => exception is AggregateException aggregateException
            ? aggregateException.Flatten().InnerExceptions.All(IsNonFatal)
            : exception is not OutOfMemoryException
                and not StackOverflowException
                and not AccessViolationException
                and not AppDomainUnloadedException
                and not BadImageFormatException;

    internal static bool IsNonFatalForBuilder(Exception exception)
        => exception is AggregateException aggregateException
            ? aggregateException.Flatten().InnerExceptions.All(IsNonFatalForBuilder)
            : IsNonFatal(exception)
                && exception is not CannotUnloadAppDomainException
                and not ThreadAbortException;

    internal static bool IsNonFatalForStatusReporting(Exception exception)
        => exception is AggregateException aggregateException
            ? aggregateException.Flatten().InnerExceptions.All(IsNonFatalForStatusReporting)
            : IsNonFatalForBuilder(exception)
                && exception is not InvalidProgramException;
}

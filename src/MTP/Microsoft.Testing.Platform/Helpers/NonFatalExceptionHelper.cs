// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Helpers;

internal static class NonFatalExceptionHelper
{
    public static bool IsNonFatalException(Exception exception)
        => exception is AggregateException aggregateException
            ? aggregateException.Flatten().InnerExceptions.All(IsNonFatalException)
            : exception is not OutOfMemoryException
                and not StackOverflowException
                and not AccessViolationException
                and not AppDomainUnloadedException
                and not BadImageFormatException
                and not CannotUnloadAppDomainException
                and not InvalidProgramException
                and not ThreadAbortException;

    // Preserve the builder's existing cleanup behavior until its InvalidProgramException policy is confirmed.
    public static bool IsNonFatalForBuilder(Exception exception)
        => exception is AggregateException aggregateException
            ? aggregateException.Flatten().InnerExceptions.All(IsNonFatalForBuilder)
            : exception is InvalidProgramException || IsNonFatalException(exception);
}

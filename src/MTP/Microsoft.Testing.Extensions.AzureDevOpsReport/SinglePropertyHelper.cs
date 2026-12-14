// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;

namespace Microsoft.Testing.Extensions.AzureDevOpsReport;

internal static class SinglePropertyHelper
{
    internal static TProperty GetSingleOrDefaultValue<TProperty>(TProperty? existingProperty, TProperty property)
        where TProperty : class, IProperty
        => existingProperty is not null
            ? throw new InvalidOperationException($"Found multiple properties of type '{typeof(TProperty)}'.")
            : property;
}

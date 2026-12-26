// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;

namespace MSTest.Analyzers.Helpers;

internal static class CombinatorialDataHelper
{
    public static bool HasUnresolvedAttributeType(AttributeData attribute)
        => attribute.AttributeClass is null or { TypeKind: TypeKind.Error };

    public static bool ImplementsInterface(AttributeData attribute, INamedTypeSymbol interfaceType)
        => attribute.AttributeClass?.AllInterfaces.Contains(interfaceType, SymbolEqualityComparer.Default) == true;

    public static InferredValueKind ClassifyParameter(IParameterSymbol parameter, out ITypeSymbol type, out bool isNullable)
    {
        type = parameter.Type;
        isNullable = false;
        if (parameter.RefKind != RefKind.None)
        {
            return InferredValueKind.None;
        }

        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
            isNullable = true;
        }

        // Keep this classification in sync with CombinatorialValuesUtilities.GetValuesFor(Type).
        return type.SpecialType switch
        {
            SpecialType.System_Boolean => InferredValueKind.Boolean,
            SpecialType.System_Int32 => InferredValueKind.Int32,
            _ => type.TypeKind == TypeKind.Enum ? InferredValueKind.Enum : InferredValueKind.None,
        };
    }

    internal enum InferredValueKind
    {
        None,
        Boolean,
        Int32,
        Enum,
    }
}

// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MSTest.Analyzers.Helpers;

internal static class SyntaxRemovalHelper
{
    public static Document RemoveAttributeFromList(Document document, SyntaxNode root, AttributeSyntax attribute)
    {
        if (attribute.Parent is not AttributeListSyntax attributeList)
        {
            return document;
        }

        const SyntaxRemoveOptions options = SyntaxRemoveOptions.KeepExteriorTrivia | SyntaxRemoveOptions.AddElasticMarker;
        SyntaxNode newRoot = attributeList.Attributes.Count == 1
            ? root.RemoveNode(attributeList, options)!
            : root.ReplaceNode(attributeList, attributeList.RemoveNode(attribute, options)!);

        return document.WithSyntaxRoot(newRoot);
    }

    public static Document RemoveArgumentFromList(Document document, SyntaxNode root, AttributeArgumentSyntax argument)
    {
        if (argument.Parent is not AttributeArgumentListSyntax argumentList)
        {
            return document;
        }

        if (argumentList.Arguments.Count == 1)
        {
            return document.WithSyntaxRoot(root.RemoveNode(argumentList, SyntaxRemoveOptions.KeepNoTrivia)!);
        }

        AttributeArgumentListSyntax? newArgumentList = argumentList.RemoveNode(argument, SyntaxRemoveOptions.KeepNoTrivia);
        return newArgumentList is null
            ? document
            : document.WithSyntaxRoot(root.ReplaceNode(argumentList, newArgumentList));
    }
}

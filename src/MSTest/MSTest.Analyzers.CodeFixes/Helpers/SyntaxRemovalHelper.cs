// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MSTest.Analyzers.Helpers;

/// <summary>
/// Shared logic for code fixes that remove an attribute or an attribute argument, dropping the enclosing
/// list when the removed node is its only child.
/// </summary>
internal static class SyntaxRemovalHelper
{
    /// <summary>
    /// Removes <paramref name="attribute"/> from <paramref name="attributeList"/>, or removes the whole list when
    /// the attribute is its only element. Exterior trivia is kept so surrounding blank lines and comments survive.
    /// </summary>
    /// <returns>The updated root.</returns>
    public static SyntaxNode RemoveAttributeFromList(SyntaxNode root, AttributeListSyntax attributeList, AttributeSyntax attribute)
        => attributeList.Attributes.Count == 1
            ? root.RemoveNode(attributeList, SyntaxRemoveOptions.KeepExteriorTrivia | SyntaxRemoveOptions.AddElasticMarker)!
            : root.ReplaceNode(
                attributeList,
                attributeList.RemoveNode(attribute, SyntaxRemoveOptions.KeepExteriorTrivia | SyntaxRemoveOptions.AddElasticMarker)!);

    /// <summary>
    /// Removes <paramref name="argument"/> from <paramref name="argumentList"/>, or removes the whole argument list
    /// (so no empty parentheses remain) when the argument is its only element. No trivia is kept.
    /// </summary>
    /// <returns>The updated root.</returns>
    public static SyntaxNode RemoveArgumentFromList(SyntaxNode root, AttributeArgumentListSyntax argumentList, AttributeArgumentSyntax argument)
        => argumentList.Arguments.Count == 1
            ? root.RemoveNode(argumentList, SyntaxRemoveOptions.KeepNoTrivia)!
            : root.ReplaceNode(argumentList, argumentList.RemoveNode(argument, SyntaxRemoveOptions.KeepNoTrivia)!);
}

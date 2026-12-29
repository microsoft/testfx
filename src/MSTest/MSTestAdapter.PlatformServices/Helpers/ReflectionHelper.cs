// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Helpers;

/// <summary>
/// Helper methods for extracting test metadata from reflection operations.
/// </summary>
internal static class ReflectionHelper
{
    /// <summary>
    /// Get categories applied to the test method.
    /// </summary>
    /// <param name="reflectionOperations">The reflection operations to use.</param>
    /// <param name="categoryAttributeProvider">The member to inspect.</param>
    /// <param name="owningType">The reflected type that owns <paramref name="categoryAttributeProvider"/>.</param>
    /// <returns>Categories defined.</returns>
    public static string[] GetTestCategories(this IReflectionOperations reflectionOperations, MemberInfo categoryAttributeProvider, Type owningType)
    {
        // Iterate the cached attribute arrays directly to avoid LINQ iterator/state-machine
        // allocations. This follows the same allocation-free pattern used by GetTestPropertiesAsTraits.
        Attribute[] methodAttributes = reflectionOperations.GetCustomAttributesCached(categoryAttributeProvider);
        Attribute[] typeAttributes = reflectionOperations.GetCustomAttributesCached(owningType);
        Attribute[] assemblyAttributes = reflectionOperations.GetCustomAttributesCached(owningType.Assembly);

        List<string>? categories = null;

        foreach (Attribute attribute in methodAttributes)
        {
            if (attribute is TestCategoryBaseAttribute categoryAttr)
            {
                (categories ??= []).AddRange(categoryAttr.TestCategories);
            }
        }

        foreach (Attribute attribute in typeAttributes)
        {
            if (attribute is TestCategoryBaseAttribute categoryAttr)
            {
                (categories ??= []).AddRange(categoryAttr.TestCategories);
            }
        }

        foreach (Attribute attribute in assemblyAttributes)
        {
            if (attribute is TestCategoryBaseAttribute categoryAttr)
            {
                (categories ??= []).AddRange(categoryAttr.TestCategories);
            }
        }

        return categories is null ? [] : [.. categories];
    }

    /// <summary>
    /// KeyValue pairs that are provided by <see cref="TestPropertyAttribute"/> and <see cref="TestPropertiesBaseAttribute"/>
    /// attributes of the given test method and of its reflected test class, in that order.
    /// </summary>
    /// <param name="reflectionOperations">The reflection operations to use.</param>
    /// <param name="testPropertyProvider">The member to inspect.</param>
    /// <returns>List of traits.</returns>
    public static TestTrait[] GetTestPropertiesAsTraits(this IReflectionOperations reflectionOperations, MethodInfo testPropertyProvider)
    {
        Attribute[] attributesFromMethod = reflectionOperations.GetCustomAttributesCached(testPropertyProvider);
        Attribute[] attributesFromClass = testPropertyProvider.ReflectedType is { } testClass ? reflectionOperations.GetCustomAttributesCached(testClass) : [];
        int traitCount = CountTestPropertyTraits(attributesFromMethod) + CountTestPropertyTraits(attributesFromClass);
        // Stryker disable once Block: With no traits, the remainder only allocates an empty array and performs no-op scans.
        if (traitCount == 0)
        {
            // This is the common case that we optimize for. This method used to be an iterator (uses yield return) which is allocating unnecessarily in common cases.
            return [];
        }

        var traits = new TestTrait[traitCount];
        int index = AddTestPropertyTraits(attributesFromMethod, traits, 0);
        AddTestPropertyTraits(attributesFromClass, traits, index);

        return traits;
    }

    private static int CountTestPropertyTraits(Attribute[] attributes)
    {
        int count = 0;
        foreach (Attribute attribute in attributes)
        {
            switch (attribute)
            {
                case TestPropertyAttribute:
                    count++;
                    break;
                case TestPropertiesBaseAttribute testProperties:
                    count += testProperties.Properties.Count;
                    break;
            }
        }

        return count;
    }

    private static int AddTestPropertyTraits(Attribute[] attributes, TestTrait[] traits, int index)
    {
        foreach (Attribute attribute in attributes)
        {
            switch (attribute)
            {
                case TestPropertyAttribute testProperty:
                    traits[index++] = new TestTrait(testProperty.Name, testProperty.Value);
                    break;
                case TestPropertiesBaseAttribute testProperties:
                    IReadOnlyList<KeyValuePair<string, string>> properties = testProperties.Properties;
                    for (int i = 0; i < properties.Count; i++)
                    {
                        traits[index++] = new TestTrait(properties[i].Key, properties[i].Value);
                    }

                    break;
            }
        }

        return index;
    }
}

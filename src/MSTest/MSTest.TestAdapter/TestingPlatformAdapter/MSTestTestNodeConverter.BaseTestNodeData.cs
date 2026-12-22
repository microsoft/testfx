// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Extensions;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

internal static partial class MSTestTestNodeConverter
{
    /// <summary>
    /// Caches the immutable base representation used to create every node for a test element.
    /// </summary>
    /// <remarks>
    /// A conversion still creates a distinct <see cref="TestNode"/> and <see cref="PropertyBag"/> for every message.
    /// Only immutable properties are shared. Properties that expose mutable arrays are materialized from private
    /// snapshots for each node. The weak key naturally bounds the cache to the lifetime of the element.
    /// <para>
    /// Although <see cref="UnitTestElement"/> is mutable while discovery constructs it, the element is fully
    /// specialized before its first node is published. Data-row and source transformations create distinct element
    /// clones, so later lifecycle messages for one element observe the same base metadata captured here.
    /// </para>
    /// </remarks>
#pragma warning disable IDE0028 // ConditionalWeakTable is not collection-expression-constructible on .NET Framework (CS9174).
    private static readonly ConditionalWeakTable<UnitTestElement, BaseTestNodeData> BaseTestNodeDataCache = new();
#pragma warning restore IDE0028

    private sealed class BaseTestNodeData
    {
        private readonly TestMetadataProperty[] _categoryMetadata;
        private readonly TestMetadataProperty[] _traitMetadata;
        private readonly string[]? _trxCategories;
        private readonly string[]? _trxWorkItemIds;
        private readonly TestFileLocationProperty? _fileLocation;
        private readonly ParsedManagedName? _parsedManagedName;
        private readonly string _fullClassName;
        private readonly string _testMethodName;
        private TrxFullyQualifiedTypeNameProperty? _trxFullyQualifiedTypeNameProperty;
        private TrxTestDefinitionName? _trxTestDefinitionName;

        private BaseTestNodeData(
            TestNodeUid uid,
            string displayName,
            TestMetadataProperty[] categoryMetadata,
            TestMetadataProperty[] traitMetadata,
            string[]? trxCategories,
            string[]? trxWorkItemIds,
            TestFileLocationProperty? fileLocation,
            ParsedManagedName? parsedManagedName,
            string fullClassName,
            string testMethodName)
        {
            Uid = uid;
            DisplayName = displayName;
            _categoryMetadata = categoryMetadata;
            _traitMetadata = traitMetadata;
            _trxCategories = trxCategories;
            _trxWorkItemIds = trxWorkItemIds;
            _fileLocation = fileLocation;
            _parsedManagedName = parsedManagedName;
            _fullClassName = fullClassName;
            _testMethodName = testMethodName;
        }

        public TestNodeUid Uid { get; }

        public string DisplayName { get; }

        public static BaseTestNodeData Create(UnitTestElement element)
        {
            TestMethod testMethod = element.TestMethod;

            string[]? categories = element.TestCategory is { Length: > 0 } testCategories
                ? [.. testCategories]
                : null;
            TestMetadataProperty[] categoryMetadata;
            if (categories is null)
            {
                categoryMetadata = [];
            }
            else
            {
                categoryMetadata = new TestMetadataProperty[categories.Length];
                for (int i = 0; i < categoryMetadata.Length; i++)
                {
                    categoryMetadata[i] = new TestMetadataProperty(categories[i], string.Empty);
                }
            }

            TestTrait[]? traits = element.Traits;
            TestMetadataProperty[] traitMetadata;
            if (traits is null)
            {
                traitMetadata = [];
            }
            else
            {
                traitMetadata = new TestMetadataProperty[traits.Length];
                for (int i = 0; i < traitMetadata.Length; i++)
                {
                    traitMetadata[i] = new TestMetadataProperty(traits[i].Name, traits[i].Value);
                }
            }

            TestFileLocationProperty? fileLocation = null;
            if (element.DeclaringFilePath is not null)
            {
                var position = new LinePosition(element.DeclaringLineNumber ?? -1, -1);
                fileLocation = new TestFileLocationProperty(element.DeclaringFilePath, new(position, position));
            }

            ParsedManagedName? parsedManagedName = GetParsedManagedName(testMethod);
            return new BaseTestNodeData(
                new TestNodeUid(element.GetTestId().ToString()),
                testMethod.DisplayName,
                categoryMetadata,
                traitMetadata,
                categories,
                element.WorkItemIds is { Length: > 0 } workItemIds ? [.. workItemIds] : null,
                fileLocation,
                parsedManagedName,
                testMethod.FullClassName,
                testMethod.Name);
        }

        public void AddProperties(PropertyBag properties, bool isTrxEnabled)
        {
            if (isTrxEnabled && _trxCategories is not null)
            {
                properties.Add(new TrxCategoriesProperty([.. _trxCategories]));
            }

            if (isTrxEnabled && _trxWorkItemIds is not null)
            {
                properties.Add(new TrxWorkItemsProperty([.. _trxWorkItemIds]));
            }

            for (int i = 0; i < _categoryMetadata.Length; i++)
            {
                properties.Add(_categoryMetadata[i]);
            }

            for (int i = 0; i < _traitMetadata.Length; i++)
            {
                properties.Add(_traitMetadata[i]);
            }

            if (_fileLocation is not null)
            {
                properties.Add(_fileLocation);
            }

            if (_parsedManagedName is not null)
            {
                properties.Add(_parsedManagedName.ToProperty());
            }
        }

        public TrxTestDefinitionName GetTrxTestDefinitionName()
        {
            if (_trxTestDefinitionName is { } cached)
            {
                return cached;
            }

            var created = new TrxTestDefinitionName(DisplayName);
            Interlocked.CompareExchange(ref _trxTestDefinitionName, created, null);
            return _trxTestDefinitionName!;
        }

        public TrxFullyQualifiedTypeNameProperty GetTrxFullyQualifiedTypeNameProperty()
        {
            if (_trxFullyQualifiedTypeNameProperty is { } cached)
            {
                return cached;
            }

            string fullyQualifiedTypeName = _parsedManagedName is not null
                ? _parsedManagedName.FullyQualifiedTypeName
                : !StringEx.IsNullOrEmpty(_fullClassName)
                    ? _fullClassName
                    : throw new InvalidOperationException($"The test method '{_testMethodName}' does not have a fully qualified class name.");

            var created = new TrxFullyQualifiedTypeNameProperty(fullyQualifiedTypeName);
            Interlocked.CompareExchange(ref _trxFullyQualifiedTypeNameProperty, created, null);
            return _trxFullyQualifiedTypeNameProperty!;
        }
    }
}

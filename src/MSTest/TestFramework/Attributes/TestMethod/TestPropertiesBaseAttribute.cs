// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Base class for custom attributes that apply several test properties to a test method or test class.
/// </summary>
/// <remarks>
/// <para>
/// Derive from this attribute when a single domain-specific attribute should emit multiple name/value pairs.
/// For example, a <c>[TestFeature(Feature.Checkout)]</c> attribute can emit both a <c>Component</c> and an
/// <c>Owner</c> property. To apply a single property directly, use <see cref="TestPropertyAttribute"/>.
/// </para>
/// <para>
/// The properties are captured when the attribute is constructed and behave like the properties applied with
/// <see cref="TestPropertyAttribute"/>: they can be used to filter tests, are reported as test metadata, and are
/// available through <see cref="TestContext.Properties"/>. Like <see cref="TestPropertyAttribute"/>, they don't
/// change built-in behavior; for example, emitting a <c>Priority</c> property doesn't set the test priority.
/// </para>
/// <para>
/// Declare <see cref="AttributeUsageAttribute"/> on the derived attribute, for example
/// <c>[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]</c>. When .NET
/// reflection collects attributes inherited from base classes or overridden methods, it only honors the usage
/// declared on the concrete attribute type, so without it an inherited application can be dropped.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public abstract class TestPropertiesBaseAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TestPropertiesBaseAttribute"/> class that applies no properties.
    /// </summary>
    protected TestPropertiesBaseAttribute()
        => Properties = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="TestPropertiesBaseAttribute"/> class.
    /// </summary>
    /// <param name="properties">
    /// The name/value pairs to apply to the test, in order. Entries whose name is <see langword="null"/> or empty
    /// are ignored, and <see langword="null"/> values are replaced with an empty string.
    /// </param>
    protected TestPropertiesBaseAttribute(params KeyValuePair<string, string>[] properties)
    {
        // NOTE: Don't throw from here: an exception would fail the GetCustomAttributes() call for the whole member.
        if (properties is null || properties.Length == 0)
        {
            Properties = [];
            return;
        }

        var validProperties = new List<KeyValuePair<string, string>>(properties.Length);
        foreach (KeyValuePair<string, string> property in properties)
        {
            if (string.IsNullOrEmpty(property.Key))
            {
                continue;
            }

            validProperties.Add(new KeyValuePair<string, string>(property.Key, property.Value ?? string.Empty));
        }

        Properties = validProperties.AsReadOnly();
    }

    /// <summary>
    /// Gets the name/value pairs applied to the test, in declaration order.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> Properties { get; }
}

// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.ComponentModel;

using Microsoft.VisualStudio.TestTools.UnitTesting.Internal;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Enum to specify whether the data is stored as property, in method, or in field.
/// </summary>
public enum DynamicDataSourceType
{
    /// <summary>
    /// Data is declared as property.
    /// </summary>
    Property = 0,

    /// <summary>
    /// Data is declared in method.
    /// </summary>
    Method = 1,

    /// <summary>
    /// The data source type is auto-detected.
    /// </summary>
    AutoDetect = 2,

    /// <summary>
    /// Data is declared as field.
    /// </summary>
    Field = 3,
}

/// <summary>
/// Attribute to define dynamic data for a test method.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class DynamicDataAttribute : Attribute, ITestDataSource, ITestDataSourceEmptyDataSourceExceptionInfo, ITestDataSourceIgnoreCapability
{
    private readonly string _dynamicDataSourceName;
    private readonly object?[] _dynamicDataSourceArguments = [];
    [DynamicallyAccessedMembers(DynamicDataOperations.RequiredMemberTypes)]
    private readonly Type? _dynamicDataDeclaringType;

    internal DynamicDataSourceType SourceType { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="DynamicDataAttribute"/> class.
    /// </summary>
    /// <param name="dynamicDataSourceName">
    /// The name of method, property, or field having test data.
    /// </param>
    /// <param name="dynamicDataSourceType">
    /// Specifies whether the data is stored as property, in method, or in field.
    /// </param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public DynamicDataAttribute(string dynamicDataSourceName, DynamicDataSourceType dynamicDataSourceType)
    {
        _dynamicDataSourceName = dynamicDataSourceName;
        SourceType = dynamicDataSourceType;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DynamicDataAttribute"/> class.
    /// </summary>
    /// <param name="dynamicDataSourceName">
    /// The name of method, property, or field having test data.
    /// </param>
    public DynamicDataAttribute(string dynamicDataSourceName)
    {
        _dynamicDataSourceName = dynamicDataSourceName;
        SourceType = DynamicDataSourceType.AutoDetect;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DynamicDataAttribute"/> class.
    /// </summary>
    /// <param name="dynamicDataSourceName">
    /// The name of method, property, or field having test data.
    /// </param>
    /// <param name="dynamicDataSourceArguments">
    /// Arguments to be passed to method referred to by <paramref name="dynamicDataSourceName"/>.
    /// </param>
    public DynamicDataAttribute(string dynamicDataSourceName, params object?[] dynamicDataSourceArguments)
    {
        _dynamicDataSourceName = dynamicDataSourceName;
        SourceType = DynamicDataSourceType.AutoDetect;
        _dynamicDataSourceArguments = dynamicDataSourceArguments;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DynamicDataAttribute"/> class when the test data is present in a class different
    /// from test method's class.
    /// </summary>
    /// <param name="dynamicDataSourceName">
    /// The name of method, property, or field having test data.
    /// </param>
    /// <param name="dynamicDataDeclaringType">
    /// The declaring type of property, method, or field having data. Useful in cases when declaring type is present in a class different from
    /// test method's class. If null, declaring type defaults to test method's class type.
    /// </param>
    /// <param name="dynamicDataSourceType">
    /// Specifies whether the data is stored as property, in method, or in field.
    /// </param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public DynamicDataAttribute(string dynamicDataSourceName, [DynamicallyAccessedMembers(DynamicDataOperations.RequiredMemberTypes)] Type dynamicDataDeclaringType, DynamicDataSourceType dynamicDataSourceType)
        : this(dynamicDataSourceName, dynamicDataSourceType) => _dynamicDataDeclaringType = dynamicDataDeclaringType;

    /// <summary>
    /// Initializes a new instance of the <see cref="DynamicDataAttribute"/> class when the test data is present in a class different
    /// from test method's class.
    /// </summary>
    /// <param name="dynamicDataSourceName">
    /// The name of method, property, or field having test data.
    /// </param>
    /// <param name="dynamicDataDeclaringType">
    /// The declaring type of property, method, or field having data. Useful in cases when declaring type is present in a class different from
    /// test method's class. If null, declaring type defaults to test method's class type.
    /// </param>
    public DynamicDataAttribute(string dynamicDataSourceName, [DynamicallyAccessedMembers(DynamicDataOperations.RequiredMemberTypes)] Type dynamicDataDeclaringType)
        : this(dynamicDataSourceName) => _dynamicDataDeclaringType = dynamicDataDeclaringType;

    /// <summary>
    /// Initializes a new instance of the <see cref="DynamicDataAttribute"/> class when the test data is present in a class different
    /// from test method's class.
    /// </summary>
    /// <param name="dynamicDataSourceName">
    /// The name of method, property, or field having test data.
    /// </param>
    /// <param name="dynamicDataDeclaringType">
    /// The declaring type of property, method, or field having data. Useful in cases when declaring type is present in a class different from
    /// test method's class. If null, declaring type defaults to test method's class type.
    /// </param>
    /// <param name="dynamicDataSourceArguments">
    /// Arguments to be passed to method referred to by <paramref name="dynamicDataSourceName"/>.
    /// </param>
    public DynamicDataAttribute(string dynamicDataSourceName, [DynamicallyAccessedMembers(DynamicDataOperations.RequiredMemberTypes)] Type dynamicDataDeclaringType, params object?[] dynamicDataSourceArguments)
        : this(dynamicDataSourceName)
    {
        _dynamicDataDeclaringType = dynamicDataDeclaringType;
        _dynamicDataSourceArguments = dynamicDataSourceArguments;
    }

    /// <summary>
    /// Gets or sets the name of method used to customize the display name in test results.
    /// </summary>
    public string? DynamicDataDisplayName { get; set; }

    /// <summary>
    /// Gets or sets the declaring type used to customize the display name in test results.
    /// </summary>
    [DynamicallyAccessedMembers(DynamicDataOperations.RequiredMemberTypes)]
    public Type? DynamicDataDisplayNameDeclaringType { get; set; }

    /// <summary>
    /// Gets or sets a reason to ignore this dynamic data source. Setting the property to non-null value will ignore the dynamic data source.
    /// </summary>
    public string? IgnoreMessage { get; set; }

    /// <inheritdoc />
    public IEnumerable<object[]> GetData(MethodInfo methodInfo)
        => DynamicDataOperations.GetData(_dynamicDataDeclaringType, SourceType, _dynamicDataSourceName, _dynamicDataSourceArguments, methodInfo);

    /// <inheritdoc />
    public string? GetDisplayName(MethodInfo methodInfo, object?[]? data)
    {
        if (DynamicDataDisplayName is null)
        {
            return TestDataSourceUtilities.ComputeDefaultDisplayName(methodInfo, data);
        }

        Type? dynamicDisplayNameDeclaringType = DynamicDataDisplayNameDeclaringType ?? DynamicDataOperations.GetTestMethodDeclaringType(methodInfo);
        // Stryker disable once all : debug-only invariant; the declaring type is always resolved here, so the assertion never fires.
        DebugEx.Assert(dynamicDisplayNameDeclaringType is not null, "Declaring type of test data cannot be null.");

        // Prefer the source-generated accessor when available, so the display-name method is invoked without
        // reflecting over the declaring type (trim / Native AOT safe). Falls back to reflection otherwise.
        return DynamicDataSourceResolver.TryGetDisplayName(dynamicDisplayNameDeclaringType, DynamicDataDisplayName, methodInfo, data, out string? displayName)
            ? displayName
            : GetDisplayNameByReflection(dynamicDisplayNameDeclaringType, DynamicDataDisplayName, methodInfo, data);
    }

    private static string? GetDisplayNameByReflection([DynamicallyAccessedMembers(DynamicDataOperations.RequiredMemberTypes)] Type dynamicDisplayNameDeclaringType, string displayNameMethodName, MethodInfo methodInfo, object?[]? data)
    {
        MethodInfo method = dynamicDisplayNameDeclaringType.GetTypeInfo().GetDeclaredMethod(displayNameMethodName)
            ?? throw new ArgumentNullException($"{DynamicDataSourceType.Method} {displayNameMethodName}");
        ParameterInfo[] parameters = method.GetParameters();
        if (parameters.Length != 2
            || parameters[0].ParameterType != typeof(MethodInfo)
            || parameters[1].ParameterType != typeof(object[])
            || method.ReturnType != typeof(string)
            || !method.IsStatic
            || !method.IsPublic)
        {
            throw new ArgumentNullException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    FrameworkMessages.DynamicDataDisplayName,
                    displayNameMethodName,
                    nameof(String),
                    string.Join(", ", nameof(MethodInfo), typeof(object[]).Name)));
        }

        // Try to get the display name from the method.
        return method.Invoke(null, [methodInfo, data]) as string;
    }

    /// <inheritdoc />
    string? ITestDataSourceEmptyDataSourceExceptionInfo.GetPropertyOrMethodNameForEmptyDataSourceException()
        => _dynamicDataSourceName;

    /// <inheritdoc />
    string? ITestDataSourceEmptyDataSourceExceptionInfo.GetPropertyOrMethodContainerTypeNameForEmptyDataSourceException(MethodInfo testMethodInfo)
    {
        Type? type = _dynamicDataDeclaringType ?? testMethodInfo.DeclaringType;
        // Stryker disable once all : debug-only invariant; the declaring type is always resolved here, so the assertion never fires.
        DebugEx.Assert(type is not null, "Declaring type of test data cannot be null.");
        return type.FullName;
    }
}

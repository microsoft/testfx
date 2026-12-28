// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.TestingPlatformAdapter;

internal sealed partial class MSTestDiscoveryCache
{
    private static readonly HashSet<Type> SafeAttributes =
    [
        typeof(TestClassAttribute), typeof(TestMethodAttribute), typeof(TestCategoryAttribute),
        typeof(PriorityAttribute), typeof(OwnerAttribute), typeof(DescriptionAttribute),
        typeof(WorkItemAttribute), typeof(TestPropertyAttribute), typeof(DoNotParallelizeAttribute),
        typeof(ResourceLockAttribute), typeof(DependsOnAttribute), typeof(TimeoutAttribute), typeof(ExpectedDurationAttribute),
        typeof(IgnoreAttribute), typeof(AssemblyInitializeAttribute), typeof(AssemblyCleanupAttribute),
        typeof(ClassInitializeAttribute), typeof(ClassCleanupAttribute),
        typeof(TestInitializeAttribute), typeof(TestCleanupAttribute),
        typeof(GlobalTestInitializeAttribute), typeof(GlobalTestCleanupAttribute),
        typeof(QuiescentPointAttribute), typeof(GlobalFixtureScopeStartingAttribute), typeof(GlobalFixtureScopeCompletedAttribute),
        typeof(DiscoverInternalsAttribute), typeof(ParallelizeAttribute),
        typeof(TestDataSourceOptionsAttribute), typeof(TestDataSourceDiscoveryAttribute),
    ];

    [SuppressMessage("Style", "IDE0066:Use switch expression", Justification = "Grouped labels keep each exact name separate with one shared result.")]
    private static bool IsInertBclAttributeName(string name)
    {
        switch (name)
        {
            case "System.CLSCompliantAttribute":
            case "System.ObsoleteAttribute":
            case "System.SerializableAttribute":
            case "System.AttributeUsageAttribute":
            case "System.Diagnostics.DebuggableAttribute":
            case "System.Diagnostics.DebuggerStepThroughAttribute":
            case "System.Diagnostics.DebuggerHiddenAttribute":
            case "System.Diagnostics.DebuggerNonUserCodeAttribute":
            case "System.Diagnostics.CodeAnalysis.SuppressMessageAttribute":
            case "System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute":
            case "System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembersAttribute":
            case "System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute":
            case "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute":
            case "System.Reflection.AssemblyTitleAttribute":
            case "System.Reflection.AssemblyDescriptionAttribute":
            case "System.Reflection.AssemblyConfigurationAttribute":
            case "System.Reflection.AssemblyCompanyAttribute":
            case "System.Reflection.AssemblyProductAttribute":
            case "System.Reflection.AssemblyCopyrightAttribute":
            case "System.Reflection.AssemblyTrademarkAttribute":
            case "System.Reflection.AssemblyCultureAttribute":
            case "System.Reflection.AssemblyVersionAttribute":
            case "System.Reflection.AssemblyFileVersionAttribute":
            case "System.Reflection.AssemblyInformationalVersionAttribute":
            case "System.Reflection.AssemblyMetadataAttribute":
            case "System.Runtime.Versioning.TargetFrameworkAttribute":
            case "System.Resources.NeutralResourcesLanguageAttribute":
            case "System.Runtime.Versioning.SupportedOSPlatformAttribute":
            case "System.Runtime.Versioning.UnsupportedOSPlatformAttribute":
            case "System.Runtime.Versioning.NonVersionableAttribute":
            case "System.Runtime.CompilerServices.CompilationRelaxationsAttribute":
            case "System.Runtime.CompilerServices.RuntimeCompatibilityAttribute":
            case "System.Runtime.CompilerServices.CompilerGeneratedAttribute":
            case "System.Runtime.CompilerServices.AsyncStateMachineAttribute":
            case "System.Runtime.CompilerServices.IteratorStateMachineAttribute":
            case "System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute":
            case "System.Runtime.CompilerServices.ExtensionAttribute":
            case "System.Runtime.CompilerServices.InternalsVisibleToAttribute":
            case "System.Runtime.CompilerServices.RefSafetyRulesAttribute":
            case "System.Runtime.CompilerServices.RequiredMemberAttribute":
            case "System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute":
            case "System.Runtime.CompilerServices.NullableAttribute":
            case "System.Runtime.CompilerServices.NullableContextAttribute":
            case "System.Runtime.CompilerServices.NullablePublicOnlyAttribute":
            case "System.Runtime.CompilerServices.IsReadOnlyAttribute":
            case "System.Runtime.CompilerServices.IsByRefLikeAttribute":
            case "System.Runtime.CompilerServices.NativeIntegerAttribute":
            case "System.Runtime.CompilerServices.IntrinsicAttribute":
            case "System.Runtime.CompilerServices.PreserveBaseOverridesAttribute":
            case "System.Runtime.InteropServices.ClassInterfaceAttribute":
            case "System.Runtime.InteropServices.ComVisibleAttribute":
            case "System.Runtime.CompilerServices.TypeForwardedFromAttribute":
                return true;
            default:
                return false;
        }
    }

    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2070", Justification = "This cache is disabled when dynamic code is unsupported or source-generated reflection is active.")]
    private static bool IsTypeSafe(Type type)
    {
        // New discovery-affecting metadata sources in TypeEnumerator/TestMethodValidator
        // must extend this walk before their descriptors can be reused.
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            if (!AreAttributesSafe(current.GetCustomAttributesData()))
            {
                return false;
            }

            foreach (MethodInfo method in PlatformServiceProvider.Instance.ReflectionOperations.GetRuntimeMethods(current))
            {
                if (!AreAttributesSafe(method.GetCustomAttributesData()))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsMetadataSafe(Func<bool> inspect)
    {
        try
        {
            return inspect();
        }
        catch (Exception exception) when (exception is TypeLoadException or ReflectionTypeLoadException
            or FileLoadException or FileNotFoundException or BadImageFormatException or CustomAttributeFormatException)
        {
            PlatformServiceProvider.Instance.AdapterTraceLogger.Warning(
                "MSTest discovery cache: metadata could not be inspected; retaining live discovery. {0}", exception);
            return false;
        }
    }

    private static bool AreAttributesSafe(IEnumerable<CustomAttributeData> attributes)
    {
        foreach (CustomAttributeData attribute in attributes)
        {
            Type attributeType = attribute.AttributeType;
            if (SafeAttributes.Contains(attributeType)
                || (attributeType.FullName is { } name && IsInertBclAttributeName(name)
                    && (
                        // Stryker disable once Logical: Both types are defined in the same assembly on the Linux mutation runtime.
                        attributeType.Assembly == typeof(object).Assembly
                        || attributeType.Assembly == typeof(DebuggerStepThroughAttribute).Assembly)))
            {
                continue;
            }

            if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsInfoEnabled)
            {
                PlatformServiceProvider.Instance.AdapterTraceLogger.Info(
                    "MSTest discovery cache: attribute {0} from {1} requires live discovery.",
                    attributeType.FullName, attributeType.Assembly.FullName);
            }

            return false;
        }

        return true;
    }
}

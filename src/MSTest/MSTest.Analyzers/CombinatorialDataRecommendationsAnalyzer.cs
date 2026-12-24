// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Analyzer.Utilities.Extensions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// Recommends using inferred combinatorial test data instead of explicitly repeating it.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class CombinatorialDataRecommendationsAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor PreferCombinatorialDataRule = CreateRule(
        DiagnosticIds.PreferCombinatorialDataRuleId,
        nameof(Resources.PreferCombinatorialDataTitle),
        nameof(Resources.PreferCombinatorialDataDescription));

    private static readonly DiagnosticDescriptor RedundantCombinatorialValuesRule = CreateRule(
        DiagnosticIds.RedundantCombinatorialValuesRuleId,
        nameof(Resources.RedundantCombinatorialValuesTitle),
        nameof(Resources.RedundantCombinatorialValuesDescription));

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
        = [PreferCombinatorialDataRule, RedundantCombinatorialValuesRule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(context =>
        {
            Compilation compilation = context.Compilation;
            INamedTypeSymbol? combinatorialData = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingCombinatorialCombinatorialDataAttribute);
            INamedTypeSymbol? combinatorialValues = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingCombinatorialCombinatorialValuesAttribute);
            INamedTypeSymbol? valuesProvider = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingCombinatorialICombinatorialValuesProvider);
            INamedTypeSymbol? testMethod = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingTestMethodAttribute);
            INamedTypeSymbol? dataRow = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingDataRowAttribute);
            INamedTypeSymbol? dataSource = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingITestDataSource);
            INamedTypeSymbol? cancellationToken = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemThreadingCancellationToken);
            if (combinatorialData is null || combinatorialValues is null || valuesProvider is null
                || testMethod is null || dataRow is null || dataSource is null)
            {
                return;
            }

            context.RegisterSymbolAction(
                context =>
                {
                    var method = (IMethodSymbol)context.Symbol;
                    ImmutableArray<AttributeData> attributes = method.GetAttributes();
                    if (attributes.Any(IsUnresolved)
                        || !attributes.Any(attribute => attribute.AttributeClass.Inherits(testMethod)))
                    {
                        return;
                    }

                    if (attributes.Any(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, combinatorialData)))
                    {
                        AnalyzeExplicitValues(context, method, combinatorialValues, valuesProvider);
                    }
                    else
                    {
                        AnalyzeRows(context, method, attributes, dataRow, dataSource, valuesProvider, cancellationToken);
                    }
                },
                SymbolKind.Method);
        });
    }

    private static DiagnosticDescriptor CreateRule(string id, string titleResourceName, string descriptionResourceName)
    {
        LocalizableResourceString titleResource = new(titleResourceName, Resources.ResourceManager, typeof(Resources));
        return DiagnosticDescriptorHelper.Create(
            id,
            titleResource,
            titleResource,
            new LocalizableResourceString(descriptionResourceName, Resources.ResourceManager, typeof(Resources)),
            Category.Usage,
            DiagnosticSeverity.Info,
            isEnabledByDefault: true);
    }

    private static void AnalyzeExplicitValues(
        SymbolAnalysisContext context, IMethodSymbol method, INamedTypeSymbol combinatorialValues, INamedTypeSymbol valuesProvider)
    {
        foreach (IParameterSymbol parameter in method.Parameters)
        {
            ImmutableArray<AttributeData> attributes = parameter.GetAttributes();
            if (attributes.Any(IsUnresolved))
            {
                continue;
            }

            AttributeData? explicitValues = attributes.FirstOrDefault(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, combinatorialValues));
            if (explicitValues is null || attributes.Count(attribute => Implements(attribute, valuesProvider)) != 1
                || GetInferredValues(parameter, out ITypeSymbol type) is not { Length: > 0 } inferredValues
                || GetArguments(explicitValues) is not { } arguments || arguments.Length != inferredValues.Length)
            {
                continue;
            }

            if (MatchesSequence(arguments, type, inferredValues)
                && explicitValues.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken) is { } syntax)
            {
                context.ReportDiagnostic(syntax.CreateDiagnostic(RedundantCombinatorialValuesRule));
            }
        }
    }

    private static void AnalyzeRows(
        SymbolAnalysisContext context,
        IMethodSymbol method,
        ImmutableArray<AttributeData> attributes,
        INamedTypeSymbol dataRow,
        INamedTypeSymbol dataSource,
        INamedTypeSymbol valuesProvider,
        INamedTypeSymbol? cancellationToken)
    {
        var rows = new List<AttributeData>();
        foreach (AttributeData attribute in attributes)
        {
            if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, dataRow) && attribute.NamedArguments.IsEmpty)
            {
                rows.Add(attribute);
            }
            else if (Implements(attribute, dataSource))
            {
                return;
            }
        }

        if (rows.Count < 2)
        {
            return;
        }

        int parameterCount = method.Parameters.Length;
        if (parameterCount > 0 && method.Parameters[parameterCount - 1] is { RefKind: RefKind.None } last
            && SymbolEqualityComparer.Default.Equals(last.Type, cancellationToken))
        {
            parameterCount--;
        }

        var domains = new (ITypeSymbol Type, ImmutableArray<object?> Values)[parameterCount];
        int combinationCount = 1;
        for (int i = 0; i < method.Parameters.Length; i++)
        {
            IParameterSymbol parameter = method.Parameters[i];
            if (parameter.GetAttributes().Any(attribute => IsUnresolved(attribute) || Implements(attribute, valuesProvider)))
            {
                return;
            }

            if (i < parameterCount)
            {
                ImmutableArray<object?> values = GetInferredValues(parameter, out ITypeSymbol type);
                if (values.IsDefaultOrEmpty || values.Length > rows.Count / combinationCount)
                {
                    return;
                }

                domains[i] = (type, values);
                combinationCount *= values.Length;
            }
        }

        if (combinationCount != rows.Count)
        {
            return;
        }

        int rowIndex = 0;
        foreach (AttributeData row in rows)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (GetArguments(row) is not { } arguments || arguments.Length != parameterCount)
            {
                return;
            }

            // Discovery derives case IDs from row indices, so matching the set alone is not enough.
            int remaining = rowIndex++;
            for (int i = parameterCount - 1; i >= 0; i--)
            {
                (ITypeSymbol type, ImmutableArray<object?> values) = domains[i];
                if (!MatchesValue(arguments[i], type, values[remaining % values.Length]))
                {
                    return;
                }

                remaining /= values.Length;
            }
        }

        context.ReportDiagnostic(method.CreateDiagnostic(PreferCombinatorialDataRule));
    }

    private static ImmutableArray<object?> GetInferredValues(IParameterSymbol parameter, out ITypeSymbol type)
    {
        type = parameter.Type;
        if (parameter.RefKind != RefKind.None)
        {
            return [];
        }

        ImmutableArray<object?>.Builder values = ImmutableArray.CreateBuilder<object?>();
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
            values.Add(null);
        }

        // Keep the domains in sync with CombinatorialValuesUtilities.GetValuesFor(Type).
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean:
                values.Add(true);
                values.Add(false);
                break;
            case SpecialType.System_Int32:
                values.Add(0);
                values.Add(1);
                break;
            default:
                if (type.TypeKind != TypeKind.Enum)
                {
                    return [];
                }

                var enumValues = new List<(ulong SortKey, object Value)>();
                foreach (ISymbol member in type.GetMembers())
                {
                    if (member is IFieldSymbol { HasConstantValue: true, ConstantValue: { } value })
                    {
                        if (GetUnsignedEnumValue(value) is not ulong sortKey)
                        {
                            return [];
                        }

                        enumValues.Add((sortKey, value));
                    }
                }

                // Enum.GetNames orders members by the unsigned magnitude of their backing values.
                enumValues.Sort(static (left, right) => left.SortKey.CompareTo(right.SortKey));
                for (int i = 0; i < enumValues.Count; i++)
                {
                    if (i > 0 && enumValues[i].SortKey == enumValues[i - 1].SortKey)
                    {
                        return [];
                    }

                    values.Add(enumValues[i].Value);
                }

                break;
        }

        return values.ToImmutable();
    }

    private static ulong? GetUnsignedEnumValue(object value) => value switch
    {
        sbyte number => unchecked((byte)number),
        byte number => number,
        short number => unchecked((ushort)number),
        ushort number => number,
        int number => unchecked((uint)number),
        uint number => number,
        long number => unchecked((ulong)number),
        ulong number => number,
        _ => null,
    };

    private static ImmutableArray<TypedConstant>? GetArguments(AttributeData attribute)
    {
        if (attribute.AttributeConstructor is not { } constructor)
        {
            return null;
        }

        ImmutableArray<TypedConstant> arguments = attribute.ConstructorArguments;
        bool flattenParams = arguments.Length == 1 && constructor.Parameters is [{ IsParams: true }]
            && arguments[0].Kind == TypedConstantKind.Array && !arguments[0].IsNull;
        return flattenParams ? arguments[0].Values : arguments;
    }

    private static bool MatchesSequence(ImmutableArray<TypedConstant> arguments, ITypeSymbol type, ImmutableArray<object?> values)
    {
        for (int i = 0; i < arguments.Length; i++)
        {
            if (!MatchesValue(arguments[i], type, values[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchesValue(TypedConstant argument, ITypeSymbol type, object? expected)
        => argument.Kind != TypedConstantKind.Error
            && (argument.IsNull
                ? expected is null
                : argument.Kind != TypedConstantKind.Array && SymbolEqualityComparer.Default.Equals(argument.Type, type) && Equals(argument.Value, expected));

    private static bool IsUnresolved(AttributeData attribute)
        => attribute.AttributeClass is null || attribute.AttributeClass.TypeKind == TypeKind.Error || attribute.AttributeConstructor is null;

    private static bool Implements(AttributeData attribute, INamedTypeSymbol interfaceType)
        => attribute.AttributeClass?.AllInterfaces.Contains(interfaceType, SymbolEqualityComparer.Default) == true;
}

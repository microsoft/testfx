// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Linq.Expressions;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Provides That extension to Assert class.
/// </summary>
[StackTraceHidden]
public static partial class AssertExtensions
{
    // Constants for standardized display values
    private const string NullDisplay = "null";
    private const string NullAngleBrackets = "<null>";

    // Constants for indexer method names
    private const string GetItemMethodName = "get_Item";
    private const string GetMethodName = "Get";

    // Constants for compiler-generated patterns
    private const string AnonymousTypePrefix = "<>f__AnonymousType";
    private const string ValueWrapperPattern = "value(";
    private const string ArrayLengthWrapperPattern = "ArrayLength(";
    private const string NewKeyword = "new ";
    private const string ActionTypePrefix = "Action`";
    private const string FuncTypePrefix = "Func`";

    // Constants for collection type patterns
    private const string ListInitPattern = "`1()";

    // Constants for parenthesis limits
    private const int MaxConsecutiveParentheses = 2;

    // Sentinel placed in the evaluation cache when a sub-expression cannot be evaluated.
    // Using a reference-identity object (rather than a string) prevents accidentally
    // substituting it for a same-typed operand when rebuilding parent expressions, and
    // lets diagnostic extraction translate it to a localized "<Failed to evaluate>" display.
    private static readonly object FailedToEvaluateSentinel = new();

    /// <summary>
    /// Provides That extension to Assert class.
    /// </summary>
    extension(Assert _)
    {
        /// <summary>
        /// Evaluates a boolean condition and throws an <see cref="AssertFailedException"/> if the condition is <see
        /// langword="false"/>.
        /// </summary>
        /// <param name="condition">An expression representing the condition to evaluate. Cannot be <see langword="null"/>.</param>
        /// <param name="message">An optional message to include in the exception if the assertion fails.</param>
        /// <param name="conditionExpression">The source code of the condition expression. This parameter is automatically populated by the compiler.</param>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="condition"/> is <see langword="null"/>.</exception>
        /// <exception cref="AssertFailedException">Thrown if the evaluated condition is <see langword="false"/>.</exception>
#if NET7_0_OR_GREATER
        [RequiresDynamicCode("Calls Microsoft.VisualStudio.TestTools.UnitTesting.AssertExtensions.EvaluateExpression(Expression, Dictionary<Expression, Object>)")]
#endif
        public static void That(Expression<Func<bool>> condition, string? message = null, [CallerArgumentExpression(nameof(condition))] string? conditionExpression = null)
        {
            TelemetryCollector.TrackAssertionCall("Assert.That");

            if (condition is null)
            {
                throw new ArgumentNullException(nameof(condition));
            }

            Dictionary<Expression, object?> evaluationCache;

            if (RequiresSinglePassEvaluation(condition.Body))
            {
                // Potentially side-effecting expressions must be evaluated once while caching values.
                evaluationCache = CreateEvaluationCache();
                if (EvaluateExpression(condition.Body, evaluationCache))
                {
                    return;
                }
            }
            else
            {
                // For side-effect-free expressions, keep the fast path and only compute details on failures.
                // Prefer the expression-tree interpreter over IL-emitting compilation: the compiled delegate
                // is invoked exactly once per Assert.That call, so paying for JIT/IL generation here is pure
                // overhead compared to interpreting the (typically small) expression tree directly.
                // The preferInterpretation overload isn't available on the .NET Framework reference assemblies
                // this project builds against, so fall back to the default Compile() there.
#if NETFRAMEWORK
                bool result = condition.Compile().Invoke();
#else
                // Stryker disable once Boolean : preferInterpretation only chooses between interpreting and IL-compiling the same tree; both yield the same result.
                bool result = condition.Compile(preferInterpretation: true).Invoke();
#endif
                if (result)
                {
                    return;
                }

                evaluationCache = CreateEvaluationCache();
                EvaluateAllSubExpressions(condition.Body, evaluationCache);
            }

            var sb = new StringBuilder();
            string expressionText = conditionExpression
                ?? throw new ArgumentNullException(nameof(conditionExpression));
            if (!string.IsNullOrWhiteSpace(message))
            {
                sb.AppendLine();
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, FrameworkMessages.AssertThatMessageFormat, message));
            }

            string details = ExtractDetails(condition.Body, evaluationCache);
            if (!string.IsNullOrWhiteSpace(details))
            {
                if (sb.Length == 0)
                {
                    sb.AppendLine();
                }

                sb.AppendLine(FrameworkMessages.AssertThatDetailsPrefix);
                sb.AppendLine(details);
            }

            TelemetryCollector.SetCurrentAssertion("Assert.That");
            Assert.ReportAssertFailed($"Assert.That({expressionText})", sb.ToString().TrimEnd());
        }
    }

#pragma warning disable IDE0028 // Keep explicit constructor for broader compiler compatibility when source-building.
    private static Dictionary<Expression, object?> CreateEvaluationCache() => new Dictionary<Expression, object?>();
#pragma warning restore IDE0028
}

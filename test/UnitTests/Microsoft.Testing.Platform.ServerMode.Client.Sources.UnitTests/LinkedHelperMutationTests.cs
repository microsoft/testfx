// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias serverclient;

using System.Collections;
using System.Diagnostics;
using System.Reflection;

using ClientIStopwatch = serverclient::Microsoft.Testing.Platform.Helpers.IStopwatch;
using ClientStopwatch = serverclient::Microsoft.Testing.Platform.Helpers.SystemStopwatch;

namespace Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests;

[TestClass]
public sealed class LinkedHelperMutationTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExceptionFlattener_AbsentExceptionDetails_PreservesNullInsteadOfEmpty(bool withException)
    {
        Exception? exception = withException ? new InvalidOperationException("exception message") : null;

        var flattened = (IEnumerable)GetClientType("Microsoft.Testing.Platform.OutputDevice.Terminal.ExceptionFlattener")
            .GetMethod("Flatten", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, ["reported failure", exception])!;

        object entry = Assert.ContainsSingle(flattened.Cast<object>());
        Assert.AreSame(typeof(ClientStopwatch).Assembly, entry.GetType().Assembly);
        Assert.AreEqual("reported failure", GetExceptionDetail(entry, "ErrorMessage"));
        Assert.AreEqual(withException ? typeof(InvalidOperationException).FullName : null, GetExceptionDetail(entry, "ErrorType"));
        Assert.IsNull(GetExceptionDetail(entry, "StackTrace"));
    }

    [TestMethod]
    public void SystemStopwatch_StartNew_StartsMeasuringWithoutAnExplicitStart()
    {
        ClientIStopwatch stopwatch = ClientStopwatch.StartNew();
        try
        {
            Stopwatch clock = Assert.IsInstanceOfType<Stopwatch>(typeof(ClientStopwatch)
                .GetField("_stopwatch", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(stopwatch));

            Assert.IsTrue(clock.IsRunning, "StartNew must start the clock without relying on elapsed-time bounds.");
        }
        finally
        {
            stopwatch.Stop();
        }
    }

    [TestMethod]
    [DataRow("array")]
    [DataRow("generic-collection")]
    [DataRow("non-generic-collection")]
    [DataRow("read-only-collection")]
    [DataRow("enumerable")]
    public void EnsureNotEmpty_EmptySequences_RejectTheNamedArgument(string shape)
    {
        IEnumerable<int> values = CreateSequence(shape, []);
        Action<IEnumerable<int>, string> notEmpty = GetSequenceGuard();

        ArgumentException exception = Assert.ThrowsExactly<ArgumentException>(() => notEmpty(values, "values"));

        Assert.AreSame(typeof(ClientStopwatch).Assembly, notEmpty.Method.DeclaringType!.Assembly);
        Assert.AreEqual("values", exception.ParamName);
        Assert.StartsWith("Argument cannot be empty.", exception.Message);
    }

    [TestMethod]
    [DataRow("array")]
    [DataRow("generic-collection")]
    [DataRow("non-generic-collection")]
    [DataRow("read-only-collection")]
    [DataRow("enumerable")]
    public void EnsureNotEmpty_NonEmptySequences_AcceptTheArgument(string shape)
    {
        IEnumerable<int> values = CreateSequence(shape, [17, 29]);
        Action<IEnumerable<int>, string> notEmpty = GetSequenceGuard();

        notEmpty(values, "values");

        Assert.AreSequenceEqual(new[] { 17, 29 }, values);
    }

    [TestMethod]
    public void EnsureNotEmpty_NullAndStringArguments_RejectOnlyTheEmptyString()
    {
        Action<IEnumerable<int>, string> sequenceNotEmpty = GetSequenceGuard();
        var stringNotEmpty = (Action<string, string>)GetClientType("Polyfills.Ensure")
            .GetMethod("NotEmpty", [typeof(string), typeof(string)])!
            .CreateDelegate(typeof(Action<string, string>));
        sequenceNotEmpty(null!, "values");
        stringNotEmpty(null!, "value");
        stringNotEmpty(" ", "value");
        stringNotEmpty("content", "value");

        ArgumentException exception = Assert.ThrowsExactly<ArgumentException>(() => stringNotEmpty(string.Empty, "value"));

        Assert.AreSame(typeof(ClientStopwatch).Assembly, stringNotEmpty.Method.DeclaringType!.Assembly);
        Assert.AreEqual("value", exception.ParamName);
        Assert.StartsWith("Argument cannot be empty.", exception.Message);
    }

    private static Type GetClientType(string name)
        => typeof(ClientStopwatch).Assembly.GetType(name, throwOnError: true)!;

    private static Action<IEnumerable<int>, string> GetSequenceGuard()
    {
        // Embedded types are hidden from compile-time references; bind the target assembly's method directly.
        MethodInfo method = GetClientType("Polyfills.Ensure").GetMethods(BindingFlags.Static | BindingFlags.Public)
            .Single(method => method.Name == "NotEmpty" && method.IsGenericMethodDefinition)
            .MakeGenericMethod(typeof(int));

        return (Action<IEnumerable<int>, string>)method.CreateDelegate(typeof(Action<IEnumerable<int>, string>));
    }

    private static string? GetExceptionDetail(object entry, string name)
        => (string?)entry.GetType().GetProperty(name)!.GetValue(entry);

    private static IEnumerable<int> CreateSequence(string shape, int[] values) => shape switch
    {
        "array" => values,
        "generic-collection" => new List<int>(values),
        "non-generic-collection" => new NonGenericCollection(values),
        "read-only-collection" => new ReadOnlyCollection(values),
        "enumerable" => Enumerate(values),
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };

    private static IEnumerable<int> Enumerate(int[] values)
    {
        foreach (int value in values)
        {
            yield return value;
        }
    }

    private sealed class NonGenericCollection(int[] values) : ICollection, IEnumerable<int>
    {
        public int Count => values.Length;

        public bool IsSynchronized => false;

        public object SyncRoot => values;

        public void CopyTo(Array array, int index) => values.CopyTo(array, index);

        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)values).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ReadOnlyCollection(int[] values) : IReadOnlyCollection<int>
    {
        public int Count => values.Length;

        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)values).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;
using System.Runtime.CompilerServices;

using Microsoft.Testing.Platform.Builder;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class NonFatalExceptionFilterTests
{
    [TestMethod]
    public void Policies_ClassifyIndividualExceptions()
    {
        foreach ((string name, Func<Exception, bool> filter, int variant) in GetPolicies())
        {
            foreach ((Exception exception, bool basic, bool builder, bool strict) in GetExceptions())
            {
                bool expected = variant switch { 0 => basic, 1 => builder, _ => strict };
                Assert.AreEqual(expected, filter(exception), $"{name}: {exception.GetType().Name}");
            }
        }
    }

    [TestMethod]
    public void Policies_ClassifyNestedAggregates()
    {
        foreach ((string name, Func<Exception, bool> filter, int variant) in GetPolicies())
        {
            Assert.IsTrue(filter(new AggregateException()), name);
            Assert.IsTrue(filter(new AggregateException(new InvalidOperationException(), new AggregateException(new Exception()))), name);
            foreach ((Exception exception, bool basic, bool builder, bool strict) in GetExceptions())
            {
                bool expected = variant switch { 0 => basic, 1 => builder, _ => strict };
                AggregateException aggregate = new(new InvalidOperationException(), new AggregateException(new Exception(), exception));
                Assert.AreEqual(expected, filter(aggregate), $"{name}: nested {exception.GetType().Name}");
            }
        }
    }

    private static (Exception Exception, bool Basic, bool Builder, bool Strict)[] GetExceptions()
        =>
        [
            (new Exception(), true, true, true),
            (new OutOfMemoryException(), false, false, false),
            (new StackOverflowException(), false, false, false),
            (new AccessViolationException(), false, false, false),
            (new AppDomainUnloadedException(), false, false, false),
            (new BadImageFormatException(), false, false, false),
            (new CannotUnloadAppDomainException(), true, false, false),
            (new InvalidProgramException(), true, true, false),
            (CreateThreadAbortException(), true, false, false),
        ];

    private static ThreadAbortException CreateThreadAbortException()
#if NETFRAMEWORK
        => (ThreadAbortException)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ThreadAbortException));
#else
        => (ThreadAbortException)RuntimeHelpers.GetUninitializedObject(typeof(ThreadAbortException));
#endif

    private static (string Name, Func<Exception, bool> Filter, int Variant)[] GetPolicies()
    {
        Assembly assembly = typeof(TestApplicationBuilder).Assembly;
        return
        [
            GetPolicy(assembly, "Builder.TestApplicationBuilder", "IsNonFatalException", 1),
            GetPolicy(assembly, "Hosts.ProgramStatusHost", "IsNonFatalException", 2),
            GetPolicy(assembly, "Services.CTRLPlusCCancellationTokenSource", "IsNonFatalException", 2),
            GetPolicy(assembly, "Extensions.InvocationLifetime.InvocationLifetimeManager", "IsNonFatal", 0),
            GetPolicy(assembly, "Extensions.InvocationLifetime.InvocationLifetimeRunner", "IsNonFatal", 0),
            GetPolicy(assembly, "Hosts.CommonHost", "IsNonFatalStopException", 0),
            GetPolicy(assembly, "Hosts.TestHostBuilder", "IsNonFatalInvocationLifetimeException", 0),
            GetPolicy(assembly, "DotnetTestConnection", "IsNonFatalControlException", 0),
        ];
    }

    private static (string, Func<Exception, bool>, int) GetPolicy(Assembly assembly, string typeName, string methodName, int variant)
    {
        Type type = assembly.GetType($"Microsoft.Testing.Platform.{typeName}", throwOnError: true)!;
        MethodInfo method = type.GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic)!;
        return (typeName, (Func<Exception, bool>)method.CreateDelegate(typeof(Func<Exception, bool>)), variant);
    }
}

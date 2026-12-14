// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Helpers;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

internal static partial class MSTestTestNodeConverter
{
    // ManagedMethodName carries the parameter types, so prefer it to match the VSTest bridge's test identity.
    private static ParsedManagedName? GetParsedManagedName(TestMethod testMethod)
        => !testMethod.HasManagedMethodAndTypeProperties || StringEx.IsNullOrEmpty(testMethod.ManagedTypeName)
            ? null
            : ParsedManagedName.Parse(testMethod);

    /// <summary>
    /// The parsed pieces of a <see cref="TestMethod"/>'s managed type and method names, retained by
    /// <see cref="BaseTestNodeData"/>.
    /// </summary>
    private sealed class ParsedManagedName
    {
        private readonly string _namespace;
        private readonly string _typeName;
        private readonly string _methodName;
        private readonly int _arity;
        private readonly string[] _parameterTypeFullNames;

        // Non-null exactly for parameterless methods, where the property is fully immutable and can therefore be
        // handed to every node. Built eagerly so the field can stay readonly: ToProperty() is called immediately
        // after every parse, so nothing is built that would not have been built anyway, and a lazy `??=` would
        // make the shared instance depend on call ordering. See ToProperty().
        private readonly TestMethodIdentifierProperty? _parameterlessProperty;

        private ParsedManagedName(string @namespace, string typeName, string methodName, int arity, string[] parameterTypeFullNames)
        {
            _namespace = @namespace;
            _typeName = typeName;
            _methodName = methodName;
            _arity = arity;
            _parameterTypeFullNames = parameterTypeFullNames;

            // AssemblyFullName and ReturnTypeFullName are not carried by the neutral model today; kept empty to
            // match the current (bridge) behavior. Populating them is a follow-up enabled by this native path.
            if (parameterTypeFullNames.Length == 0)
            {
                _parameterlessProperty = new TestMethodIdentifierProperty(
                    assemblyFullName: string.Empty, @namespace, typeName, methodName, arity, parameterTypeFullNames, returnTypeFullName: string.Empty);
            }
        }

        public static ParsedManagedName Parse(TestMethod testMethod)
        {
            // AddTestMethodIdentifier is the only caller and has already validated both managed names.
            string managedType = testMethod.ManagedTypeName!;
            string managedMethod = testMethod.ManagedMethodName!;

            ManagedNameParser.ParseManagedMethodName(managedMethod, out string methodName, out int arity, out string[]? parameterTypes);

            int lastIndexOfDot = managedType.LastIndexOf('.');
            string @namespace = lastIndexOfDot == -1 ? string.Empty : managedType[..lastIndexOfDot];
            string typeName = lastIndexOfDot == -1 ? managedType : managedType[(lastIndexOfDot + 1)..];

            return new ParsedManagedName(@namespace, typeName, methodName, arity, parameterTypes ?? []);
        }

        public TestMethodIdentifierProperty ToProperty()
        {
            // A parameterless property is fully immutable - every field is a string or int, and the empty array
            // cannot be mutated - so the same instance is handed to every node. This is the common case, and the
            // ParsedManagedName is retained by the element's base descriptor, so the several nodes one executed
            // test produces (the in-progress node, then one result node per data row and retry attempt) share it.
            if (_parameterlessProperty is not null)
            {
                return _parameterlessProperty;
            }

            // A parameterized method must keep getting its own parameter array. TestMethodIdentifierProperty
            // exposes it publicly, so aliasing one array across nodes would let a consumer that writes to it
            // corrupt every other node built from the same test method.
            return new TestMethodIdentifierProperty(
                assemblyFullName: string.Empty, _namespace, _typeName, _methodName, _arity, [.. _parameterTypeFullNames], returnTypeFullName: string.Empty);
        }

        public string FullyQualifiedTypeName
            => StringEx.IsNullOrEmpty(_namespace) ? _typeName : $"{_namespace}.{_typeName}";
    }
}

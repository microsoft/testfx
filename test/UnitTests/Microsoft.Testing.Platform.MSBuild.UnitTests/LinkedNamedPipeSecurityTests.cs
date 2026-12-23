// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedNamedPipeSecurityTests
{
    private const string PackageSid = "S-1-15-2-1-2-3-4-5-6-4294967295";
    private const string ChildSid = PackageSid + "-7-8-9-10";
    private const string OwnerSid = "S-1-5-18";

    [TestMethod]
    [DataRow(PackageSid, true)]
    [DataRow(ChildSid, true)]
    [DataRow(" s-1-15-2-1-2-3-4-5-6-4294967295 ", true)]
    [DataRow(PackageSid + "-7", false)]
    [DataRow(ChildSid + "-11", false)]
    [DataRow("S-1-15-2-1-2-3-4-5-6-4294967296", false)]
    [DataRow("S-1-15-2-1-2-3-4-5-6-+7", false)]
    [DataRow("S-1-15-3-1-2-3-4-5-6-7", false)]
    [DataRow("S-1-15-2-1", false)]
    [DataRow("S-1-15-2-2", false)]
    [DataRow("S-1-1-0", false)]
    [DataRow(" ", false)]
    [DataRow(null, false)]
    public void IsAuthorizableSandboxedApplicationIdentity_RequiresASinglePackageOrChildIdentity(string? identity, bool expected)
    {
        foreach (Type security in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServerSecurity"))
        {
            Func<string?, bool> isAuthorizable = GetSecurityMethod<Func<string?, bool>>(security, "IsAuthorizableSandboxedApplicationIdentity");

            Assert.AreEqual(expected, isAuthorizable(identity), security.Assembly.GetName().Name);
        }
    }

    [TestMethod]
    public void BuildSecurityDescriptor_GrantsTheOwnerAndOnlyTheRequestedPackagesTheirExpectedRights()
    {
        foreach (Type security in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServerSecurity"))
        {
            Func<string, IReadOnlyList<string>, string> buildDescriptor = GetSecurityMethod<Func<string, IReadOnlyList<string>, string>>(security, "BuildSecurityDescriptor");
            const string OwnerOnly = "O:S-1-5-18G:S-1-5-18D:P(A;;0x1f019f;;;S-1-5-18)";

            Assert.AreEqual(OwnerOnly, buildDescriptor(OwnerSid, []), security.Assembly.GetName().Name);
            Assert.AreEqual(
                $"{OwnerOnly}(A;;0x12019b;;;{PackageSid})(A;;0x12019b;;;{ChildSid})",
                buildDescriptor(" s-1-5-18 ", [" s-1-15-2-1-2-3-4-5-6-4294967295 ", ChildSid]),
                security.Assembly.GetName().Name);
        }
    }

    [TestMethod]
    [DataRow("S-1-1-0")]
    [DataRow(null)]
    public void BuildSecurityDescriptor_RejectsAnInvalidIdentityAfterAValidOne(string? identity)
    {
        foreach (Type security in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServerSecurity"))
        {
            Func<string, IReadOnlyList<string>, string> buildDescriptor = GetSecurityMethod<Func<string, IReadOnlyList<string>, string>>(security, "BuildSecurityDescriptor");

            ArgumentException error = Assert.ThrowsExactly<ArgumentException>(() => buildDescriptor(OwnerSid, [PackageSid, identity!]));

            Assert.AreEqual("authorizedSecurityIdentities", error.ParamName);
            Assert.Contains($"'{identity ?? "<null>"}' does not identify a single sandboxed application", error.Message);
        }
    }

    [TestMethod]
    [DataRow("session", @"LOCAL\session")]
    [DataRow(@"LOCAL\session", @"LOCAL\session")]
    [DataRow(@"local\session", @"local\session")]
    public void GetPipeNameForSandboxedApplication_DoesNotAddTheLocalPrefixTwice(string pipeName, string expected)
    {
        foreach (Type security in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServerSecurity"))
        {
            Func<string, string> qualifyName = GetSecurityMethod<Func<string, string>>(security, "GetPipeNameForSandboxedApplication");

            Assert.AreEqual(expected, qualifyName(pipeName), security.Assembly.GetName().Name);
        }
    }

    private static T GetSecurityMethod<T>(Type security, string name)
        where T : Delegate
        => (T)security.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate(typeof(T));
}

// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Marks a method that MSTest invokes immediately after an assembly or class initialization or cleanup scope completes.
/// The method to which this attribute is applied must be public, static, non-generic, have a single parameter of type
/// <see cref="FixtureScopeContext"/>, and return void, a Task, or a ValueTask.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="FixtureScopeContext.Exception"/> contains the fixture failure, if any. Exceptions thrown by the method are
/// reported as warnings and do not affect the fixture or test outcomes. Multiple methods are allowed, in unspecified order.
/// </para>
/// <para>
/// This API is experimental. It may change, break, or be removed at any time without notice.
/// </para>
/// </remarks>
[Experimental("MSTESTEXP", UrlFormat = "https://aka.ms/mstest/diagnostics#{0}")]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class GlobalFixtureScopeCompletedAttribute : Attribute;

// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if NET
using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

using ProductHash128 = TestFx.Hashing.XxHash128;

namespace Microsoft.Testing.Extensions.UnitTests;

// When Vector256 and AVX2 are available, XxHashShared never reaches its Vector128 helpers, so known-answer hash tests
// cannot notice a faulty one. These tests call the TRX copy's private helpers directly and compare them with independent
// scalar implementations of the XXH3 formulas. The test project cannot use pointers; a boxed nint binds to byte*.
[TestClass]
public sealed class TrxXxHashSimdHelperTests
{
    private const ulong Prime32One = 0x9E3779B1UL;
    private const ulong LowerHalfMask = 0xFFFFFFFFUL;

    [TestMethod]
    public void ScrambleAccumulator128_MatchesScalarFormula()
    {
        ulong[][] cases =
        [
            [1UL, 2UL, 3UL, 4UL],
            [0x0123456789ABCDEFUL, 0xFEDCBA9876543210UL, 0xA5A5A5A55A5A5A5AUL, 0x0F1E2D3C4B5A6978UL],
            [ulong.MaxValue, 0x8000000000000000UL, 0UL, ulong.MaxValue],
            [0x0000800000000000UL, 0x00007FFFFFFFFFFFUL, 0x9E3779B185EBCA87UL, 0x0000000100000001UL],
        ];

        for (int i = 0; i < cases.Length; i++)
        {
            ulong[] c = cases[i];
            Vector128<ulong> result = InvokeSimdHelper<Vector128<ulong>>("ScrambleAccumulator128", Vector128.Create(c[0], c[1]), Vector128.Create(c[2], c[3]));

            Assert.AreEqual(ScrambleReference(c[0], c[2]), result.GetElement(0), $"Case {i}, lane 0");
            Assert.AreEqual(ScrambleReference(c[1], c[3]), result.GetElement(1), $"Case {i}, lane 1");
        }
    }

    [TestMethod]
    public void MultiplyWideningLower_MultipliesEachEvenLaneByTheFollowingOddLane()
    {
        uint[][] cases =
        [
            [2U, 3U, 5U, 7U],
            [uint.MaxValue, uint.MaxValue, 0x80000001U, 0x00010003U],
            [0xDEADBEEFU, 0x01234567U, 0x89ABCDEFU, 0xFEDCBA98U],
            [0U, uint.MaxValue, uint.MaxValue, 0U],
        ];

        for (int i = 0; i < cases.Length; i++)
        {
            uint[] c = cases[i];
            Vector128<ulong> result = InvokeSimdHelper<Vector128<ulong>>("MultiplyWideningLower", Vector128.Create(c[0], c[1], c[2], c[3]));

            Assert.AreEqual((ulong)c[0] * c[1], result.GetElement(0), $"Case {i}, lane 0");
            Assert.AreEqual((ulong)c[2] * c[3], result.GetElement(1), $"Case {i}, lane 1");
        }
    }

    [TestMethod]
    [DataRow(100UL, 200UL, new byte[] { 2, 0, 0, 0, 3, 0, 0, 0, 4, 0, 0, 0, 5, 0, 0, 0 }, new uint[] { 0U, 0U, 0U, 0U }, DisplayName = "Zero secret")]
    [DataRow(1UL, 2UL, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 }, new uint[] { 3U, 4U, 5U, 6U }, DisplayName = "Small values")]
    [DataRow(ulong.MaxValue, 0x8000000000000001UL, new byte[] { 0xF3, 0x1B, 0x8E, 0xD5, 0x07, 0xA9, 0x62, 0xC4, 0x3D, 0xFE, 0x90, 0x2B, 0x75, 0xE8, 0x14, 0xB6 }, new uint[] { 0xDEADBEEFU, 0x01234567U, 0x89ABCDEFU, 0xFEDCBA98U }, DisplayName = "Wrapping accumulators")]
    [DataRow(0x0123456789ABCDEFUL, 0xFEDCBA9876543210UL, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x80 }, new uint[] { 0U, 0xFFFFFFFFU, 0x80000000U, 1U }, DisplayName = "Full-width keys")]
    public void Accumulate128_AddsSwappedDataLaneAndKeyProduct(ulong accumulator0, ulong accumulator1, byte[] source, uint[] secret)
    {
        Vector128<ulong> result = InvokeAccumulate128(Vector128.Create(accumulator0, accumulator1), source, Vector128.Create(secret[0], secret[1], secret[2], secret[3]));

        ulong data0 = BinaryPrimitives.ReadUInt64LittleEndian(source);
        ulong data1 = BinaryPrimitives.ReadUInt64LittleEndian(source.AsSpan(8));
        ulong secret0 = secret[0] | ((ulong)secret[1] << 32);
        ulong secret1 = secret[2] | ((ulong)secret[3] << 32);

        Assert.AreEqual(AccumulateReference(accumulator0, data0, data1, secret0), result.GetElement(0));
        Assert.AreEqual(AccumulateReference(accumulator1, data1, data0, secret1), result.GetElement(1));
    }

    private static ulong ScrambleReference(ulong accumulator, ulong secret)
        => unchecked(((accumulator ^ (accumulator >> 47)) ^ secret) * Prime32One);

    private static ulong AccumulateReference(ulong accumulator, ulong ownData, ulong swappedData, ulong secret)
    {
        ulong key = ownData ^ secret;
        return unchecked(accumulator + swappedData + ((key & LowerHalfMask) * (key >> 32)));
    }

    private static Vector128<ulong> InvokeAccumulate128(Vector128<ulong> accumulator, byte[] source, Vector128<uint> secret)
    {
        nint buffer = Marshal.AllocHGlobal(source.Length);
        try
        {
            Marshal.Copy(source, 0, buffer, source.Length);
            return InvokeSimdHelper<Vector128<ulong>>("Accumulate128", accumulator, buffer, secret);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static TResult InvokeSimdHelper<TResult>(string methodName, params object[] arguments)
    {
        // Resolve the helper from the TRX assembly so the test exercises the copy that ships in the TRX report.
        Type? sharedType = typeof(ProductHash128).Assembly.GetType("System.IO.Hashing.XxHashShared", throwOnError: false);
        Assert.IsNotNull(sharedType);
        MethodInfo? method = sharedType.GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(method, $"XxHashShared is expected to declare the private static helper '{methodName}'.");

        try
        {
            return (TResult)method.Invoke(null, arguments)!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
#endif

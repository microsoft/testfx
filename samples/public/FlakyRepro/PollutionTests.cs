// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

namespace FlakyRepro;

[TestClass]
public sealed class PollutionTests
{
    private static bool s_polluted;
    private static bool s_firstHalf;
    private static bool s_secondHalf;

    [TestMethod]
    public void A_Innocent() => Assert.IsFalse(s_polluted);

    [TestMethod]
    [Ignore("Skipped prefix entries must not invalidate replay.")]
    public void A_Skipped() => Assert.Fail("Ignored test must not execute.");

    [TestMethod]
    public void B_FirstIngredient() => s_firstHalf = true;

    [TestMethod]
    public void C_Polluter() => s_polluted = true;

    [TestMethod]
    public void D_SecondIngredient() => s_secondHalf = true;

    [TestMethod]
    public void E_Victim() => Assert.IsFalse(s_polluted, "Polluter changed shared state.");

    [TestMethod]
    public void F_AnotherVictim() => Assert.IsFalse(s_polluted, "Same process, second failure.");

    [TestMethod]
    public void G_JointVictim() => Assert.IsFalse(s_firstHalf && s_secondHalf, "Two ingredients are required.");

    [TestMethod]
    public void H_FailsAlone() => Assert.Fail("This test fails even in a clean process.");

    // Validation-only: when FLAKYREPRO_SCRIPT names a file, each run consumes one character
    // ('F' fails, 'P' passes). This makes nondeterministic outcomes reproducible so the
    // search's interleaved controls can be tested. Without the variable the test passes.
    [TestMethod]
    public void I_Scripted()
    {
        string? script = Environment.GetEnvironmentVariable("FLAKYREPRO_SCRIPT");
        if (script is null)
        {
            return;
        }

        string remaining = File.ReadAllText(script);
        if (remaining.Length == 0)
        {
            Assert.Fail("Outcome script exhausted.");
        }

        File.WriteAllText(script, remaining[1..]);
        Assert.AreNotEqual('F', remaining[0], "Scripted failure.");
    }
}

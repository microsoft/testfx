// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;

namespace MSTest.Windows.UIAutomation.UnitTests;

/// <summary>
/// Turns the test host into a small application with a known window and process lifetime, so that
/// the tests can drive real processes without depending on applications installed on the machine.
/// </summary>
internal static class HelperApplication
{
    public const string FirstWindowTitle = "MSTest UI Automation first window";
    public const string SecondWindowTitle = "MSTest UI Automation second window";

    private const string ModeVariable = "MSTEST_UIAUTOMATION_TESTS_HELPER_MODE";
    private const string ArgumentVariable = "MSTEST_UIAUTOMATION_TESTS_HELPER_ARGUMENT";

    // The test host that owns every helper, including helpers started by other helpers.
    private const string OwnerVariable = "MSTEST_UIAUTOMATION_TESTS_HELPER_OWNER";
    private static readonly TimeSpan MaximumLifetime = TimeSpan.FromMinutes(5);

    public static ProcessStartInfo CreateStartInfo(string mode, string argument = "")
    {
        string processPath = Environment.ProcessPath!;
        var startInfo = new ProcessStartInfo(processPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // Under 'dotnet <dll>' (for example Stryker's test runner) the helper is the same assembly.
        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add(typeof(HelperApplication).Assembly.Location);
        }

        startInfo.Environment[OwnerVariable] = Environment.GetEnvironmentVariable(OwnerVariable) ?? Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        startInfo.Environment[ModeVariable] = mode;
        startInfo.Environment[ArgumentVariable] = argument;
        return startInfo;
    }

    public static bool TryRun(out int exitCode)
    {
        string? mode = Environment.GetEnvironmentVariable(ModeVariable);
        if (mode is null)
        {
            exitCode = 0;
            return false;
        }

        StartOwnerWatchdog();
        string argument = Environment.GetEnvironmentVariable(ArgumentVariable) ?? string.Empty;
        exitCode = mode switch
        {
            "exit" => int.Parse(argument, CultureInfo.InvariantCulture),
            "sleep" => SleepForever(),
            "tree" => StartChildAndSleep(argument),
            "window" => RunWindow(argument),
            "window-on-signal" => RunWindowOnSignal(argument),
            "stubborn" => RunWindowIgnoringClose(),
            "replace" => RunReplacedWindow(argument),
            _ => throw new InvalidOperationException($"Unknown helper mode '{mode}'."),
        };
        return true;
    }

    // A helper must never outlive its test host: a test that is aborted (or a mutant that breaks process
    // termination) would otherwise leak processes that keep the runner's console handles open.
    private static void StartOwnerWatchdog()
    {
        int ownerId = int.Parse(Environment.GetEnvironmentVariable(OwnerVariable)!, CultureInfo.InvariantCulture);
        var watchdog = new Thread(() =>
        {
            try
            {
                using var owner = Process.GetProcessById(ownerId);
                owner.WaitForExit(MaximumLifetime);
            }
            catch (ArgumentException)
            {
                // The owner already exited.
            }

            Environment.Exit(-2);
        })
        {
            IsBackground = true,
        };
        watchdog.Start();
    }

    private static int SleepForever()
    {
        Thread.Sleep(Timeout.Infinite);
        return 0;
    }

    private static int StartChildAndSleep(string pidFile)
    {
        using Process child = Process.Start(CreateStartInfo("sleep"))!;
        File.WriteAllText(pidFile, child.Id.ToString(CultureInfo.InvariantCulture));
        return SleepForever();
    }

    // Argument: the delay in milliseconds before the window is shown.
    private static int RunWindow(string delayMilliseconds)
    {
        Thread.Sleep(int.Parse(delayMilliseconds, CultureInfo.InvariantCulture));
        return ShowWindow();
    }

    private static int RunWindowOnSignal(string signalFile)
    {
        while (!File.Exists(signalFile))
        {
            Thread.Sleep(50);
        }

        return ShowWindow();
    }

    private static int ShowWindow()
        => RunOnStaThread(() =>
        {
            using var form = new System.Windows.Forms.Form { Text = FirstWindowTitle };
            System.Windows.Forms.Application.Run(form);
        });

    private static int RunWindowIgnoringClose()
        => RunOnStaThread(() =>
        {
            using var form = new System.Windows.Forms.Form { Text = FirstWindowTitle };
            form.FormClosing += (_, e) => e.Cancel = true;
            System.Windows.Forms.Application.Run(form);
        });

    // Shows a first window, then replaces it with a second one once the signal file exists.
    private static int RunReplacedWindow(string signalFile)
        => RunOnStaThread(() =>
        {
            using var first = new System.Windows.Forms.Form { Text = FirstWindowTitle };
            using var poll = new System.Windows.Forms.Timer { Interval = 50 };
            poll.Tick += (_, _) =>
            {
                if (File.Exists(signalFile))
                {
                    poll.Stop();
                    first.Close();
                }
            };
            poll.Start();
            System.Windows.Forms.Application.Run(first);
            using var second = new System.Windows.Forms.Form { Text = SecondWindowTitle };
            System.Windows.Forms.Application.Run(second);
        });

    private static int RunOnStaThread(Action action)
    {
        var thread = new Thread(() => action());
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return 0;
    }
}

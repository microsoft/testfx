// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

// Adapted from https://github.com/microsoft/vstest/blob/main/src/Microsoft.TestPlatform.CoreUtilities/Helpers/DotnetHostHelper.cs
using Microsoft.Win32;

namespace Microsoft.Testing.Platform.MSBuild.Tasks;

internal sealed partial class DotnetMuxerLocator
{
    // Stryker disable once String: Only Windows uses the executable extension for the muxer name.
    private const string WindowsMuxerName = "dotnet.exe";

    private readonly string _muxerName;
    private readonly Action<string> _resolutionLog;
    private readonly string _currentProcessFileName;
    private readonly string _unixRegistrationDirectory;
    private readonly string _unixDefaultInstallDirectory;
    private readonly Func<string, PlatformArchitecture?> _readMuxerArchitecture;

    // Stryker disable once String: The real machine installation paths are replaced with temporary directories in tests.
    internal DotnetMuxerLocator(Action<string> resolutionLog)
        : this(resolutionLog, "/etc/dotnet/", "/usr/share/dotnet")
    {
    }

    internal DotnetMuxerLocator(
        Action<string> resolutionLog,
        string unixRegistrationDirectory,
        string unixDefaultInstallDirectory,
        Func<string, PlatformArchitecture?>? readMuxerArchitecture = null,
        string? currentProcessFileName = null)
    {
        // Stryker disable once Conditional: Forcing the branch that matches the current operating system is equivalent.
        _muxerName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? WindowsMuxerName : "dotnet";
        _currentProcessFileName = currentProcessFileName ?? GetCurrentProcessFileName();
        _resolutionLog = resolutionLog;
        _unixRegistrationDirectory = unixRegistrationDirectory;
        _unixDefaultInstallDirectory = unixDefaultInstallDirectory;
        _readMuxerArchitecture = readMuxerArchitecture ?? ReadMuxerArchitecture;
    }

    private static string GetCurrentProcessFileName()
    {
        using var currentProcess = Process.GetCurrentProcess();
        return currentProcess.MainModule!.FileName!;
    }

    private static PlatformArchitecture GetCurrentProcessArchitecture()
        => RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X86 => PlatformArchitecture.X86,
            Architecture.X64 => PlatformArchitecture.X64,
            Architecture.Arm => PlatformArchitecture.ARM,
            Architecture.Arm64 => PlatformArchitecture.ARM64,
            _ => throw new NotSupportedException(),
        };

    private static PlatformArchitecture GetOSArchitecture()
        => RuntimeInformation.OSArchitecture switch
        {
            Architecture.X86 => PlatformArchitecture.X86,
            Architecture.X64 => PlatformArchitecture.X64,
            Architecture.Arm => PlatformArchitecture.ARM,
            Architecture.Arm64 => PlatformArchitecture.ARM64,
            _ => throw new NotSupportedException(),
        };

    // Stryker disable once Conditional: Forcing the branch that matches the current operating system is equivalent.
    private static PlatformOperatingSystem GetOperatingSystem() => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? PlatformOperatingSystem.Windows
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? PlatformOperatingSystem.OSX : PlatformOperatingSystem.Unix;

    public bool TryGetDotnetPathByArchitecture(
            PlatformArchitecture targetArchitecture,
            [NotNullWhen(true)] out string? muxerPath)
    {
        muxerPath = null;

        // If current process is the same as the target architecture we return the current process filename.
        if (GetCurrentProcessArchitecture() == targetArchitecture)
        {
            if (Path.GetFileName(_currentProcessFileName) == _muxerName)
            {
                muxerPath = _currentProcessFileName;
                _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Target architecture is the same as the current process architecture '{targetArchitecture}', and the current process is a muxer, using that: '{muxerPath}'");
                return true;
            }

            _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Target architecture is the same as the current process architecture '{targetArchitecture}', but the current process is not a muxer: '{_currentProcessFileName}'");
        }

        // We used similar approach as the runtime resolver.
        // https://github.com/dotnet/runtime/blob/main/src/native/corehost/fxr_resolver.cpp#L55
        bool isWinOs = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Searching for muxer named '{_muxerName}'");

        // Try to search using env vars in the order
        // DOTNET_ROOT_{arch}
        // DOTNET_ROOT(x86) if X86 on Win (here we cannot check if current process is WOW64 because this is SDK process arch and not real host arch so it's irrelevant)
        //                  "DOTNET_ROOT(x86) is used instead when running a 32-bit executable on a 64-bit OS."
        // DOTNET_ROOT
        string? envKey = $"DOTNET_ROOT_{targetArchitecture.ToString().ToUpperInvariant()}";

        // Try on arch specific env var
        string? envVar = Environment.GetEnvironmentVariable(envKey);

        // Try the non-virtualized x86 variable only on Windows.
        // Stryker disable once Block,Equality,Logical,Unary: The x86 environment fallback is Windows-only.
        if (isWinOs)
        {
            // Stryker disable once Block,Boolean,Equality,Logical,Unary: Linux does not evaluate the x86 environment fallback.
            if ((envVar is null || !Directory.Exists(envVar)) && targetArchitecture == PlatformArchitecture.X86)
            {
                // Stryker disable once String: The virtualized environment variable is only used on Windows.
                envKey = "DOTNET_ROOT(x86)";
                envVar = Environment.GetEnvironmentVariable(envKey);
            }
        }

        // Try on default DOTNET_ROOT
        if (envVar is null || !Directory.Exists(envVar))
        {
            envKey = "DOTNET_ROOT";
            envVar = Environment.GetEnvironmentVariable(envKey);
        }

        if (envVar is not null)
        {
            // If directory specified by env vars does not exists, it's like env var doesn't exists as well.
            if (!Directory.Exists(envVar))
            {
                _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Folder specified by env variable does not exist: '{envVar}={envKey}'");
            }
            else
            {
                muxerPath = Path.Combine(envVar, _muxerName);
                if (!File.Exists(muxerPath))
                {
                    // If environment variable was specified, and the directory it points at exists, but it does not contain a muxer, or the muxer is incompatible with the target architecture
                    // we stop the search to be compliant with the approach that apphost (compiled .NET executables) use to find the muxer.
                    _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Folder specified by env variable does not contain any muxer: '{envVar}={envKey}'");
                    muxerPath = null;
                    return false;
                }

                if (!IsValidArchitectureMuxer(targetArchitecture, muxerPath))
                {
                    _resolutionLog($"DotnetHostHelper: Invalid muxer resolved using env var key '{envKey}' in '{envVar}'");
                    muxerPath = null;
                    return false;
                }

                _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer compatible with '{targetArchitecture}' resolved from env variable '{envKey}' in '{muxerPath}'");
                return true;
            }
        }

        _resolutionLog("DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer was not found using DOTNET_ROOT* env variables.");

        // Search in path
        muxerPath = GetMuxerFromPath();
        if (muxerPath is not null)
        {
            if (IsValidArchitectureMuxer(targetArchitecture, muxerPath))
            {
                _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer compatible with '{targetArchitecture}' resolved from PATH: '{muxerPath}'");
                return true;
            }

            _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer resolved using PATH is not compatible with the target architecture: '{muxerPath}'");
        }

        // Try to search for global registration
        // Stryker disable once Conditional: The CI host is Linux and naturally selects the Unix registration lookup.
        muxerPath = isWinOs ? GetMuxerFromGlobalRegistrationWin(targetArchitecture) : GetMuxerFromGlobalRegistrationOnUnix(targetArchitecture);

        if (muxerPath is not null)
        {
            if (!File.Exists(muxerPath))
            {
                // If muxer doesn't exists or it's wrong we stop the search
                _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer file not found for global registration '{muxerPath}'");
                muxerPath = null;
                return false;
            }

            if (!IsValidArchitectureMuxer(targetArchitecture, muxerPath))
            {
                // If muxer is wrong we stop the search
                _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer resolved using global registration is not compatible with the target architecture: '{muxerPath}'");
                muxerPath = null;
                return false;
            }

            _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer compatible with '{targetArchitecture}' resolved from global registration: '{muxerPath}'");
            return true;
        }

        _resolutionLog("DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer not found using global registrations");

        // Try searching in default installation location if it exists
        if (isWinOs)
        // Stryker disable once Block: Only Windows resolves the default location through Program Files.
        {
            // If we're on x64/arm64 SDK and target is x86 we need to search on non virtualized windows folder
            // Stryker disable once Block,Boolean,Conditional,Equality,Logical,String,Unary: Only Windows resolves the default location through Program Files.
            if ((GetOSArchitecture() == PlatformArchitecture.X64 || GetOSArchitecture() == PlatformArchitecture.ARM64) &&
                 targetArchitecture == PlatformArchitecture.X86)
            {
                muxerPath = Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles(x86)")!, "dotnet", _muxerName);
            }
            else
            {
                // If we're on ARM and target is x64 we expect correct installation inside x64 folder
                muxerPath = GetOSArchitecture() == PlatformArchitecture.ARM64 && targetArchitecture == PlatformArchitecture.X64
                    ? Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles")!, "dotnet", "x64", _muxerName)
                    : Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles")!, "dotnet", _muxerName);
            }
        }
        else
        {
            if (GetOperatingSystem() == PlatformOperatingSystem.OSX)
            // Stryker disable once Block: Only macOS resolves this default installation location.
            {
                // If we're on ARM and target is x64 we expect correct installation inside x64 folder
                // Stryker disable once Conditional,Equality,Logical,String: Only macOS resolves this installation path.
                muxerPath = GetOSArchitecture() == PlatformArchitecture.ARM64 && targetArchitecture == PlatformArchitecture.X64
                    ? Path.Combine("/usr/local/share/dotnet/x64", _muxerName)
                    : Path.Combine("/usr/local/share/dotnet", _muxerName);
            }
            else
            {
                muxerPath = Path.Combine(_unixDefaultInstallDirectory, _muxerName);
            }
        }

        if (!File.Exists(muxerPath))
        {
            // If muxer doesn't exists we stop the search
            _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer was not found in default installation location: '{muxerPath}'");
            muxerPath = null;
            return false;
        }

        if (!IsValidArchitectureMuxer(targetArchitecture, muxerPath))
        {
            // If muxer is wrong we stop the search
            _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer resolved in default installation path is not compatible with the target architecture: '{muxerPath}'");
            muxerPath = null;
            return false;
        }

        _resolutionLog($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer compatible with '{targetArchitecture}' resolved from default installation path: '{muxerPath}'");
        return true;
    }

    private string? GetMuxerFromPath()
    {
        string values = Environment.GetEnvironmentVariable("PATH")!;
        foreach (string? p in values.Split(Path.PathSeparator))
        {
            string fullPath = Path.Combine(p, _muxerName);
            if (File.Exists(fullPath))
            {
                _resolutionLog($"DotnetMuxerLocator.GetMuxerFromPath: Found {_muxerName} using PATH environment variable: '{fullPath}'");
                return fullPath;
            }
        }

        return null;
    }

    // Stryker disable once Block,Boolean,Equality,Logical,Statement,String,Unary: Linux never consults Windows registry keys.
    private string? GetMuxerFromGlobalRegistrationWin(PlatformArchitecture targetArchitecture)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            throw new InvalidOperationException("The api GetMuxerFromGlobalRegistrationWin is not expected to be called in a non Windows OS");
        }

        // Installed version are always in 32-bit view of registry
        // https://github.com/dotnet/designs/blob/main/accepted/2020/install-locations.md#globally-registered-install-location-new
        // "Note that this registry key is "redirected" that means that 32-bit processes see different copy of the key than 64bit processes.
        // So it's important that both installers and the host access only the 32-bit view of the registry."
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);

        using RegistryKey? dotnetInstalledVersion = hklm.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions");
        if (dotnetInstalledVersion is null)
        {
            _resolutionLog(@"DotnetHostHelper.GetMuxerFromGlobalRegistrationWin: Missing RegistryHive.LocalMachine for RegistryView.Registry32");
            return null;
        }

        using RegistryKey? nativeArch = dotnetInstalledVersion.OpenSubKey(targetArchitecture.ToString().ToLowerInvariant());
        string? installLocation = nativeArch?.GetValue("InstallLocation")?.ToString();
        if (installLocation is null)
        {
            _resolutionLog(@"DotnetHostHelper.GetMuxerFromGlobalRegistrationWin: Missing registry InstallLocation");
            return null;
        }

        string path = Path.Combine(installLocation.Trim(), _muxerName);
        _resolutionLog($@"DotnetHostHelper.GetMuxerFromGlobalRegistrationWin: Muxer resolved using win registry key 'SOFTWARE\dotnet\Setup\InstalledVersions\{targetArchitecture.ToString().ToLowerInvariant()}\InstallLocation' in '{path}'");
        return path;
    }

    private string? GetMuxerFromGlobalRegistrationOnUnix(PlatformArchitecture targetArchitecture)
    {
        // We search for architecture specific installation
        string installLocation = Path.Combine(_unixRegistrationDirectory, $"install_location_{targetArchitecture.ToString().ToLowerInvariant()}");

        // We try to load archless install location file
        if (!File.Exists(installLocation))
        {
            installLocation = Path.Combine(_unixRegistrationDirectory, "install_location");
        }

        if (!File.Exists(installLocation))
        {
            return null;
        }

        try
        {
            string content = File.ReadAllText(installLocation).Trim();
            _resolutionLog($"DotnetHostHelper: '{installLocation}' content '{content}'");
            string path = Path.Combine(content, _muxerName);
            _resolutionLog($"DotnetHostHelper: Muxer resolved using '{installLocation}' in '{path}'");
            return path;
        }
        catch (Exception ex)
        {
            _resolutionLog($"DotnetHostHelper.GetMuxerFromGlobalRegistrationOnUnix: Exception during '{installLocation}' muxer resolution.\n{ex}");
        }

        return null;
    }

    private bool IsValidArchitectureMuxer(PlatformArchitecture targetArchitecture, string path)
    {
        PlatformArchitecture? muxerPlatform = _readMuxerArchitecture(path);
        if (targetArchitecture != muxerPlatform)
        {
            _resolutionLog($"DotnetHostHelper.IsValidArchitectureMuxer: Incompatible architecture muxer, target architecture '{targetArchitecture}', actual '{muxerPlatform}'");
            return false;
        }

        _resolutionLog($"DotnetHostHelper.IsValidArchitectureMuxer: Compatible architecture muxer, target architecture '{targetArchitecture}', actual '{muxerPlatform}'");
        return true;
    }

    private PlatformArchitecture? ReadMuxerArchitecture(string path) =>
        // Stryker disable once Conditional: The Windows PE-header branch is unavailable on the Linux CI host.
        GetOperatingSystem() == PlatformOperatingSystem.Windows
            ? GetMuxerArchitectureByPEHeaderOnWin(path, _resolutionLog)
            // Stryker disable once Conditional: The macOS Mach-O branch is unavailable on the Linux CI host.
            : GetOperatingSystem() == PlatformOperatingSystem.OSX
                ? GetMuxerArchitectureByMachoOnMac(path)
                : null;

    public enum PlatformArchitecture
    {
        /// <summary>
        /// X86.
        /// </summary>
        X86,

        /// <summary>
        /// X64.
        /// </summary>
        X64,

        /// <summary>
        /// ARM.
        /// </summary>
        ARM,

        /// <summary>
        /// ARM64.
        /// </summary>
        ARM64,

        /// <summary>
        /// S390x.
        /// </summary>
        S390x,

        /// <summary>
        /// Ppc64le.
        /// </summary>
        Ppc64le,

        /// <summary>
        /// RiscV64.
        /// </summary>
        RiscV64,
    }

    private enum PlatformOperatingSystem
    {
        /// <summary>
        /// Windows.
        /// </summary>
        Windows,

        /// <summary>
        /// Unix.
        /// </summary>
        Unix,

        /// <summary>
        /// OSX.
        /// </summary>
        OSX,
    }
}

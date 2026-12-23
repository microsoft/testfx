#Requires -Version 7.0
# Local experiment only. Run after .\build.cmd -pack -c Release, not as part of pack.
param([ValidateRange(1, 1000)][int] $Runs = 24)

$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'This experiment cross-publishes from Windows x64.'
}

$repo = Split-Path $PSScriptRoot
$dotnet = Join-Path $repo '.dotnet\dotnet.exe'
$shipping = Join-Path $repo 'artifacts\packages\Release\Shipping'
$root = Join-Path $repo "artifacts\tmp\r2r-$([guid]::NewGuid().ToString('N'))"
$platform = 'Microsoft.Testing.Platform'
$packages = [ordered]@{
    $platform = '3.0.0-dev'
    'MSTest.TestFramework' = '5.0.0-dev'
    'MSTest.TestAdapter' = '5.0.0-dev'
}
$rids = 'win-x64', 'linux-x64'
$frameworks = 'net10.0', 'net11.0'

function Invoke-Build($folder, $name, $arguments) {
    Push-Location $folder
    try {
        & $dotnet @arguments -c Release "-bl:$name.binlog" --nologo -v:q -nr:false
        if ($LASTEXITCODE) { throw "$name failed ($LASTEXITCODE) in $folder" }
    }
    finally { Pop-Location }
}

function Add-ImageGroup($package) {
    # Only modify private copies of unsigned local builds. Use the whole managed DLL group,
    # including the adapter's platform services and the framework's compatibility forwarder.
    $zip = [IO.Compression.ZipFile]::Open($package, 'Update')
    try {
        if ($zip.GetEntry('.signature.p7s')) { throw "Unexpected signed package: $package" }
        foreach ($tfm in $frameworks) {
            $dlls = @($zip.Entries | Where-Object FullName -Match "^lib/$([regex]::Escape($tfm))/[^/]+\.dll$")
            if (!$dlls) { throw "No $tfm implementation in $package" }
            foreach ($rid in $rids) {
                foreach ($dll in $dlls) {
                    $source = Join-Path $root "publish\$tfm\$rid\$($dll.Name)"
                    if ($rid -eq 'linux-x64') {
                        $musl = Join-Path $root "publish\$tfm\linux-musl-x64\$($dll.Name)"
                        if ((Get-FileHash $source).Hash -ne (Get-FileHash $musl).Hash) {
                            throw "Linux and musl publishes differ for $tfm/$($dll.Name). Recheck before sharing images."
                        }
                    }
                    $entry = "runtimes/$rid/$($dll.FullName)"
                    if ($zip.GetEntry($entry)) { throw "Already present: $entry" }
                    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $source, $entry) | Out-Null
                }
            }
        }
    }
    finally { $zip.Dispose() }
}

New-Item -ItemType Directory $root | Out-Null
Write-Output "Experiment: $root"
foreach ($file in 'Directory.Build.props', 'Directory.Packages.props') {
    Set-Content "$root\$file" '<Project />'
}
Copy-Item "$repo\eng\Net11FrameworkReferences.targets" "$root\Directory.Build.targets"

$previousCache = $env:NUGET_PACKAGES
$apps = [ordered]@{}
try {
    foreach ($mode in 'il', 'core', 'group') {
        $dir = Join-Path $root $mode
        $feed = New-Item -ItemType Directory "$dir\feed"
        $env:NUGET_PACKAGES = "$dir\cache"
        Copy-Item "$shipping\*-dev.nupkg" $feed
        foreach ($id in $packages.Keys) {
            $version = $packages[$id]
            $package = Get-Item "$feed\$id.$version.nupkg"
            if ($mode -eq 'group' -or ($mode -eq 'core' -and $id -eq $platform)) {
                Add-ImageGroup $package.FullName
            }
            $package.Refresh()
            Write-Output "$mode $id $($package.Length) bytes"
        }
        Set-Content "$dir\NuGet.config" @'
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="feed" />
    <add key="public" value="https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <clear />
    <packageSource key="local"><package pattern="MSTest.*" /><package pattern="Microsoft.Testing.*" /></packageSource>
    <packageSource key="public"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
'@
        $app = New-Item -ItemType Directory "$dir\app"
        Set-Content "$app\Probe.csproj" @'
<Project Sdk="MSTest.Sdk/5.0.0-dev">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <TargetFramework Condition="'$(ProbeFramework)' != ''">$(ProbeFramework)</TargetFramework>
    <TestingExtensionsProfile>None</TestingExtensionsProfile>
    <!-- Ignore an inherited environment variable; the sdk mode opts in with -p:EnableMSTestReadyToRun=true. -->
    <EnableMSTestReadyToRun>false</EnableMSTestReadyToRun>
  </PropertyGroup>
</Project>
'@
        Set-Content "$app\Probe.cs" -Encoding utf8BOM @'
using System;
using System.Runtime;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class StartupTests
{
    [TestMethod]
    public void RunProbe()
    {
        if (Environment.GetEnvironmentVariable("PROBE_JIT_COUNT") is string path)
        {
            System.IO.File.WriteAllText(path, JitInfo.GetCompiledMethodCount().ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        Assert.IsNull(Environment.GetEnvironmentVariable("PROBE_FORCE_FAILURE"));
    }
}
'@
        Invoke-Build -Folder $app -Name build -Arguments @('build')
        $apps[$mode] = "$app\bin\Release\net10.0"
        foreach ($id in $packages.Keys) {
            $version = $packages[$id]
            $cached = "$env:NUGET_PACKAGES\$id\$version\$id.$version.nupkg"
            if ((Get-FileHash $cached).Hash -ne (Get-FileHash "$feed\$id.$version.nupkg").Hash) {
                throw "Wrong package restored: $cached"
            }
        }
        if ($mode -eq 'il') {
            foreach ($tfm in $frameworks) {
                foreach ($rid in $rids + 'linux-musl-x64') {
                    Invoke-Build -Folder $app -Name "$tfm-$rid" -Arguments @('publish', '-r', $rid, '--self-contained', 'false',
                        "-p:ProbeFramework=$tfm", '-p:PublishReadyToRun=true', '-o', "$root\publish\$tfm\$rid")
                }
            }
            Invoke-Build -Folder $app -Name sdk -Arguments @('build', '-p:EnableMSTestReadyToRun=true', '-p:MSTestReadyToRunScope=All')
            $apps['sdk'] = "$app\bin\Release\net10.0\win-x64"
            $apps['publish'] = "$root\publish\net10.0\win-x64"
        }
        if ($mode -eq 'group') {
            Invoke-Build -Folder $app -Name net11 -Arguments @('build', '-p:ProbeFramework=net11.0')
        }
    }
}
finally { $env:NUGET_PACKAGES = $previousCache }

function Invoke-Probe($mode, [switch] $Trace) {
    $start = [Diagnostics.ProcessStartInfo]::new($dotnet, 'Probe.dll --progress off --ansi off --output Detailed')
    $start.WorkingDirectory = $apps[$mode]
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.Environment['TESTINGPLATFORM_TELEMETRY_OPTOUT'] = '1'
    # The probe matches English output; MTP gives TESTINGPLATFORM_UI_LANGUAGE precedence over DOTNET_CLI_UI_LANGUAGE.
    $start.Environment['TESTINGPLATFORM_UI_LANGUAGE'] = 'en-US'
    $start.Environment['DOTNET_CLI_UI_LANGUAGE'] = 'en-US'
    # The environment is copied from the caller; only traced launches may write diagnostics.
    $start.Environment.Remove('DOTNET_ReadyToRunLogFile') | Out-Null
    $start.Environment.Remove('PROBE_JIT_COUNT') | Out-Null
    if ($mode -eq 'excluded') {
        $start.Environment['DOTNET_ReadyToRunExcludeList'] = 'Microsoft.Testing.Platform MSTest.TestFramework MSTest.TestAdapter MSTestAdapter.PlatformServices'
    }
    if ($Trace) {
        $start.Environment['DOTNET_ReadyToRunLogFile'] = "$root\$mode.loader"
        $start.Environment['PROBE_JIT_COUNT'] = "$root\$mode.jit"
    }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    try {
        $output = $process.StandardOutput.ReadToEnd()
        $process.WaitForExit()
        $timer.Stop()
        if ($process.ExitCode -or $output -notmatch '(?m)^passed RunProbe ' -or $output -notmatch '(?m)^  total: 1\r?$') {
            throw "$mode exited $($process.ExitCode): $output"
        }
        if ($Trace) {
            $output | Set-Content "$root\$mode.txt"
            $log = Get-Content "$root\$mode.loader.$($process.Id)"
            foreach ($id in @($packages.Keys) + 'MSTestAdapter.PlatformServices' + 'Probe') {
                $loaded = @($log | Where-Object { $_.EndsWith("\$id.dll`".") })
                $expected = if ($mode -eq 'excluded' -and $id -ne 'Probe') {
                    'Ready to Run disabled - module on exclusion list'
                } elseif ($mode -eq 'publish' -or ($mode -in 'sdk', 'group', 'net11' -and $id -ne 'Probe') -or ($mode -eq 'core' -and $id -eq $platform)) {
                    'Ready to Run initialized successfully'
                } else {
                    'Ready to Run header not found'
                }
                if ($loaded.Count -ne 1 -or !$loaded[0].StartsWith($expected)) {
                    throw "Unexpected $mode load of ${id}: $loaded"
                }
            }
        }
        return $timer.Elapsed.TotalMilliseconds
    }
    finally { $process.Dispose() }
}

$apps['excluded'] = $apps['group']
$modes = @($apps.Keys)
$apps['net11'] = "$root\group\app\bin\Release\net11.0"
Invoke-Probe net11 -Trace | Out-Null
foreach ($mode in $modes) {
    Invoke-Probe $mode -Trace | Out-Null
    1..3 | ForEach-Object { Invoke-Probe $mode | Out-Null }
}
$samples = foreach ($run in 0..($Runs - 1)) {
    for ($i = 0; $i -lt $modes.Count; $i++) {
        $mode = $modes[($run + $i) % $modes.Count]
        [pscustomobject]@{ Run = $run; Mode = $mode; Milliseconds = Invoke-Probe $mode }
    }
}
$samples | Export-Csv "$root\samples.csv"
foreach ($mode in $modes) {
    $times = @($samples | Where-Object Mode -eq $mode | Select-Object -ExpandProperty Milliseconds | Sort-Object)
    $mid = [math]::Floor($Runs / 2)
    $median = ($times[$mid] + $times[$Runs - 1 - $mid]) / 2
    Write-Output ('{0}: {1:N1} ms [{2:N1}, {3:N1}], JIT count {4}' -f $mode, $median, $times[0], $times[-1], (Get-Content "$root\$mode.jit"))
}

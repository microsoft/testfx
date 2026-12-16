param(
    [Parameter(Mandatory)]
    [string] $Destination
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$Destination = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $Destination) {
    throw "Acceptance pilot staging directory already exists: $Destination"
}

$repo = Join-Path $Destination 'repo'
$worker = Join-Path $Destination 'worker'
New-Item -ItemType Directory -Path "$repo\eng", $worker | Out-Null

# Source Link needs a valid Git root, but Git is not available on the Helix workers.
git init --quiet --template= $repo
if ($LASTEXITCODE -ne 0) {
    throw "Initializing the staged empty Git repository failed with exit code $LASTEXITCODE."
}

function Copy-PayloadDirectory($relativePath, $pattern = '*') {
    $source = Join-Path $root $relativePath
    if (-not (Test-Path -LiteralPath $source -PathType Container)) {
        throw "Acceptance pilot input is missing: $source"
    }

    robocopy $source (Join-Path $repo $relativePath) $pattern /E /NFL /NDL /NJH /NJS /NP /R:2 /W:2 /XJ | Out-Host
    if ($LASTEXITCODE -ge 8) {
        throw "Copy of '$source' failed with robocopy exit code $LASTEXITCODE."
    }
}

Copy-Item -LiteralPath "$root\global.json", "$root\Directory.Packages.props" -Destination $repo
Copy-Item -LiteralPath "$root\eng\Net11FrameworkReferences.targets" -Destination "$repo\eng"
Copy-Item -LiteralPath "$PSScriptRoot\run-acceptance-pilot.ps1" -Destination $worker

# These smoke cases need the SDK and frameworks, but not the installed WASM workloads.
$sdkVersion = (Get-Content -LiteralPath "$root\global.json" -Raw | ConvertFrom-Json).sdk.version
New-Item -ItemType Directory -Path "$repo\.dotnet" | Out-Null
Copy-Item -LiteralPath "$root\.dotnet\dotnet.exe" -Destination "$repo\.dotnet"
Copy-PayloadDirectory ".dotnet\sdk\$sdkVersion"
Copy-PayloadDirectory '.dotnet\host\fxr'
Copy-PayloadDirectory '.dotnet\shared'
# Reference packs may be installed under packs or library-packs depending on the SDK.
foreach ($directory in 'packs', 'library-packs') {
    if (Test-Path -LiteralPath "$root\.dotnet\$directory") {
        Get-ChildItem -LiteralPath "$root\.dotnet\$directory" -Directory |
            Where-Object Name -Match '^(Microsoft\.(NETCore|AspNetCore|WindowsDesktop)\.App\.(Ref|Host\.win-x64|Runtime\.win-x64)|NETStandard\.Library\.Ref)$' |
            ForEach-Object { Copy-PayloadDirectory ".dotnet\$directory\$($_.Name)" }
    }
}

foreach ($project in 'MSTest.Acceptance.IntegrationTests', 'Microsoft.Testing.Platform.Acceptance.IntegrationTests') {
    Copy-PayloadDirectory "artifacts\bin\$project\Release"
    $hosts = @(Get-ChildItem -LiteralPath "$repo\artifacts\bin\$project\Release" -Recurse -File -Filter "$project.runtimeconfig.json")
    if ($hosts.Count -ne 1 -or -not (Test-Path -LiteralPath (Join-Path $hosts[0].DirectoryName "$project.dll") -PathType Leaf)) {
        throw "Expected one runnable Release host for '$project', found $($hosts.Count) runtime configs."
    }
}

Copy-PayloadDirectory 'artifacts\packages\Release' '*.nupkg'
Copy-PayloadDirectory 'artifacts\tmp\Release\packages' '*.nupkg'
if (-not (Get-ChildItem -LiteralPath "$repo\artifacts\packages\Release\Shipping" -File -Filter '*.nupkg')) {
    throw 'The acceptance pilot has no shipping packages.'
}

$bytes = (Get-ChildItem -LiteralPath $Destination -Recurse -File -Force | Measure-Object Length -Sum).Sum
Write-Host "Staged acceptance pilot: $bytes uncompressed bytes."
exit 0

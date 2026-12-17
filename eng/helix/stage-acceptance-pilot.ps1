param(
    [Parameter(Mandatory)]
    [string] $Destination
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$Destination = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $Destination) {
    throw "Acceptance pilot staging directory already exists: $Destination"
}

$payload = Join-Path $Destination 'payload'
$worker = Join-Path $Destination 'worker'
New-Item -ItemType Directory -Path $payload, $worker | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'run-acceptance-pilot.py') -Destination $worker

# Only send the reviewed commit, not checkout metadata, ignored files or local edits.
$sourceArchive = Join-Path $payload 'source.tar'
git -C $root archive --format=tar "--output=$sourceArchive" HEAD
if ($LASTEXITCODE -ne 0) {
    throw "Archiving tracked acceptance inputs failed with exit code $LASTEXITCODE."
}

$dotnet = $IsWindows ? 'dotnet.exe' : 'dotnet'
$inputs = @(
    ".dotnet/$dotnet"
    '.dotnet/sdk'
    '.dotnet/shared'
    '.dotnet/host'
    'artifacts/bin/MSTest.Acceptance.IntegrationTests/Release'
    'artifacts/bin/Microsoft.Testing.Platform.Acceptance.IntegrationTests/Release'
    'artifacts/packages/Release'
    'artifacts/tmp/Release/packages'
)
foreach ($directory in 'library-packs', 'metadata', 'packs', 'sdk-manifests', 'template-packs', 'templates', 'x86') {
    if (Test-Path -LiteralPath (Join-Path $root ".dotnet/$directory")) {
        $inputs += ".dotnet/$directory"
    }
}
foreach ($inputPath in $inputs) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $inputPath))) {
        throw "Acceptance payload input is missing: $inputPath"
    }
}
foreach ($project in 'MSTest.Acceptance.IntegrationTests', 'Microsoft.Testing.Platform.Acceptance.IntegrationTests') {
    $hostPath = Join-Path $root "artifacts/bin/$project/Release"
    $configs = @(Get-ChildItem -LiteralPath $hostPath -File -Recurse -Filter "$project.runtimeconfig.json")
    if ($configs.Count -ne 1 -or -not (Test-Path -LiteralPath (Join-Path $configs[0].DirectoryName "$project.dll") -PathType Leaf)) {
        throw "Expected one runnable Release host for '$project', found $($configs.Count) runtime configs."
    }
}
if (-not (Get-ChildItem -LiteralPath (Join-Path $root 'artifacts/packages/Release/Shipping') -File -Filter '*.nupkg')) {
    throw 'The acceptance payload has no shipping packages.'
}

# Keep Unix executable modes and workload symlinks inside the tar, rather than relying on Helix ZIP extraction.
tar -cf (Join-Path $payload 'runtime.tar') -C $root @inputs
if ($LASTEXITCODE -ne 0) {
    throw "Archiving acceptance binaries, SDK and packages failed with exit code $LASTEXITCODE."
}

$gitRoot = Join-Path $Destination 'repo'
git init --quiet --template= $gitRoot
if ($LASTEXITCODE -ne 0) {
    throw "Initializing the staged empty Git repository failed with exit code $LASTEXITCODE."
}
# Arcade derives package metadata such as PackageProjectUrl from the origin remote, as in a CI checkout.
git -C $gitRoot remote add origin https://github.com/microsoft/testfx
if ($LASTEXITCODE -ne 0) {
    throw "Adding the origin remote to the staged Git repository failed with exit code $LASTEXITCODE."
}
tar -cf (Join-Path $payload 'git-root.tar') -C $gitRoot .git
if ($LASTEXITCODE -ne 0) {
    throw "Archiving the empty Git root failed with exit code $LASTEXITCODE."
}

$bytes = (Get-ChildItem -LiteralPath $payload -File | Measure-Object Length -Sum).Sum
Write-Host "Staged acceptance pilot: $bytes uncompressed bytes."

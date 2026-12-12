[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+$')][string]$Tag,
    [ValidateRange(0,65534)][int]$BuildNumber = 0,
    [switch]$Publish
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if ($Publish) {
        $tagCommit = git rev-parse --verify "refs/tags/$Tag^{commit}"
        if ($LASTEXITCODE -ne 0) { throw "Check out the existing release tag $Tag." }
        $head = git rev-parse HEAD
        if ($head -ne $tagCommit -or (git status --porcelain --untracked-files=normal)) {
            throw 'Publish from a clean checkout of the tagged commit.'
        }
    }
    $version = $Tag.Substring(1)
    $package = if ($BuildNumber) { "$Tag-build.$BuildNumber" } else { $Tag }
    $output = "bin/package/$package"
    & .\build.cmd -o $output "-p:Version=$version" "-p:FileVersion=$version.$BuildNumber" "-p:InformationalVersion=$package"
    if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }

    foreach ($test in '--test-layouts','--test-flow','--test-protocol') {
        dotnet "$output/AudioInspector.dll" $test
        if ($LASTEXITCODE -ne 0) { throw "Test failed: $test" }
    }
    & .\Test-Inventory.ps1 -ReleaseDirectory $output
    $assets = @('AudioInspector.exe','AudioInspector.dll','AudioInspector.deps.json','AudioInspector.runtimeconfig.json','collector.exe') |
        ForEach-Object { (Get-Item -LiteralPath (Join-Path $output $_)).FullName }
    $archive = "bin/GraphAudio-$package-win-x64.zip"
    Compress-Archive -LiteralPath ($assets + (Get-Item README.md).FullName) -DestinationPath $archive -Force
    $checksum = "$archive.sha256"
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($archive))" | Set-Content -LiteralPath $checksum -Encoding ascii
    Write-Host "Built $archive"
    if ($Publish) {
        gh release create $Tag $archive $checksum --repo jrpally/windows_audio_graph --verify-tag --generate-notes --title "GraphAudio $Tag"
        if ($LASTEXITCODE -ne 0) { throw 'GitHub release creation failed. Check the release and its assets before retrying.' }
    }
} finally {
    Pop-Location
}




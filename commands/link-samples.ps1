<#
.SYNOPSIS
    Makes the package's samples compile in the development project (uvjson/).

.DESCRIPTION
    Unity ignores Samples~ folders, and the package manager refuses "file:" packages located inside Assets.
    So each sample with a package.json is linked into uvjson/Packages as an embedded package. The link points at
    the real files: edits made in the Editor land in Samples~. Links are git-ignored, so run this once per clone,
    with the Editor closed. The development project also compiles without them, only without the samples' tests.

.PARAMETER Remove
    Removes the links instead. The samples themselves aren't touched.
#>
param([switch]$Remove)

$ErrorActionPreference = 'Stop'

$project = Join-Path (Split-Path $PSScriptRoot -Parent) 'uvjson'
$samples = Join-Path $project 'Assets/root/Samples~'
# Junctions need no administrator rights; they exist only on Windows
$linkType = if ([IO.Path]::DirectorySeparatorChar -eq '\') { 'Junction' } else { 'SymbolicLink' }

foreach ($sample in Get-ChildItem -LiteralPath $samples -Directory) {
    $manifest = Join-Path $sample.FullName 'package.json'
    if (-not (Test-Path -LiteralPath $manifest)) { continue }

    $name = (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).name
    $link = Join-Path $project "Packages/$name"
    $existing = Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue

    if ($existing -and -not $existing.LinkType) {
        throw "$link exists and isn't a link. Move it away first."
    }

    # Deletes the link only, never what it points at
    if ($existing) { [IO.Directory]::Delete($existing.FullName) }

    if ($Remove) {
        Write-Host "Removed $name"
        continue
    }

    New-Item -ItemType $linkType -Path $link -Target $sample.FullName | Out-Null
    Write-Host "Linked $name -> $($sample.FullName)"
}

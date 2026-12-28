<#
.SYNOPSIS
Checks or sets the version, which Visual Studio needs in three files.
.EXAMPLE
./eng/Version.ps1                    # check that the three files agree
./eng/Version.ps1 -Expected 0.2.0    # also check the value
./eng/Version.ps1 -Set 0.2.0         # change all three
#>
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Set,
    [string]$Expected
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$places = [ordered]@{
    'Directory.Build.props'                                              = '(?<=<Version>)[^<]+'
    'src/AndroidDeviceExplorer.Vsix/source.extension.vsixmanifest'       = '(?<=<Identity [^>]*\bVersion=")[^"]+'
    'src/AndroidDeviceExplorer.Vsix/AndroidDeviceExplorerPackage.cs'     = '(?<=InstalledProductRegistration\("#110", "#112", ")[^"]+'
}
$found = foreach ($place in $places.GetEnumerator()) {
    $path = Join-Path $root $place.Key
    $text = [IO.File]::ReadAllText($path)
    $match = [regex]::Match($text, $place.Value)
    if (-not $match.Success) { throw "No version found in $($place.Key)." }
    if ($Set) {
        [IO.File]::WriteAllText($path, $text.Remove($match.Index, $match.Length).Insert($match.Index, $Set))
        $Set
    }
    else { $match.Value }
}
$versions = @($found | Select-Object -Unique)
if ($versions.Count -ne 1) { throw "The files have different versions: $($found -join ', '). Run eng/Version.ps1 -Set <version>." }
if ($Expected -and $versions[0] -ne $Expected) { throw "The code has version $($versions[0]), not $Expected." }
"Version $($versions[0])"

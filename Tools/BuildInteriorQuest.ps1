# Build the personal branch's Quest APK from a separate temporary copy.
# Usage: ./Tools/BuildInteriorQuest.ps1 (optionally -UnityExe C:/path/to/Unity.exe)
[CmdletBinding()]
param ([string] $UnityExe)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (-not $UnityExe) {
    $version = ((Get-Content -LiteralPath "$project/ProjectSettings/ProjectVersion.txt")[0] -split ': ')[1]
    $UnityExe = Join-Path $env:ProgramFiles "Unity/Hub/Editor/$version/Editor/Unity.exe"
}
if (-not (Test-Path -LiteralPath $UnityExe -PathType Leaf)) { throw "Unity Editor not found at $UnityExe" }
$android = Join-Path (Split-Path -Parent $UnityExe) 'Data/PlaybackEngines/AndroidPlayer'
foreach ($module in 'SDK','NDK','OpenJDK') {
    if (-not (Test-Path -LiteralPath (Join-Path $android $module))) { throw "Install Unity Android Build Support with $module." }
}
$run = [guid]::NewGuid().ToString('N')
$snapshot = Join-Path ([IO.Path]::GetTempPath()) ("uikea-quest-" + $run)
New-Item -ItemType Directory -Path $snapshot | Out-Null
foreach ($folder in 'Assets','Packages','ProjectSettings') {
    Copy-Item -LiteralPath (Join-Path $project $folder) -Destination (Join-Path $snapshot $folder) -Recurse
}
Copy-Item -LiteralPath "$PSScriptRoot/InteriorSnapshotBuild.cs" -Destination "$snapshot/Assets/Editor/InteriorSnapshotBuild.cs"
$log = Join-Path $snapshot 'build.log'
Write-Host "Building in $snapshot"
$argsString = '-batchmode -nographics -quit -projectPath "' + $snapshot + '" -buildTarget Android -executeMethod InteriorSnapshotBuild.Build -logFile "' + $log + '"'
$p = Start-Process -FilePath $UnityExe -ArgumentList $argsString -WindowStyle Hidden -PassThru
$p.WaitForExit()
$apk = Join-Path $snapshot 'InteriorDecoration-test.apk'
if ($p.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $apk)) { throw "Build failed. See $log" }
$output = Join-Path $project ("Builds/InteriorQuest/" + $run)
New-Item -ItemType Directory -Force -Path $output | Out-Null
Copy-Item -LiteralPath $apk -Destination $output
Copy-Item -LiteralPath $log -Destination $output
$scratchRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)
$scratchPath = (Resolve-Path -LiteralPath $snapshot).Path
if ([IO.Path]::GetDirectoryName($scratchPath) -eq $scratchRoot -and
    [IO.Path]::GetFileName($scratchPath) -eq ("uikea-quest-" + $run)) {
    Remove-Item -LiteralPath $scratchPath -Recurse -Force
}
Write-Output (Join-Path $output 'InteriorDecoration-test.apk')

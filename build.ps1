param(
    [string]$GameDir = 'D:\SteamLibrary\steamapps\common\Hollow Knight Silksong',
    [string]$Dest = (Join-Path $PSScriptRoot 'dist\BepInEx\plugins\DefectLax')
)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameDir 'Hollow Knight Silksong_Data\Managed'
$loader = Join-Path $GameDir 'BepInEx\core'
$refs = @('mscorlib','System','System.Core','netstandard','UnityEngine','UnityEngine.CoreModule','UnityEngine.ParticleSystemModule','UnityEngine.ImageConversionModule','UnityEngine.AnimationModule','UnityEngine.Physics2DModule') | ForEach-Object { "/r:$managed\$_.dll" }
$refs += "/r:$loader\BepInEx.dll"
$refs += "/r:$loader\0Harmony.dll"
$null = New-Item -ItemType Directory -Path $Dest -Force
$src = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs').FullName
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /nostdlib /noconfig /target:library /optimize+ "/out:$Dest\DefectLax.dll" $refs $src
if ($LASTEXITCODE) { throw 'Compiler failed' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Art') -Destination $Dest -Recurse -Force
if ($Dest -eq (Join-Path $PSScriptRoot 'dist\BepInEx\plugins\DefectLax')) {
    Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'installer') -File |
        Copy-Item -Destination (Join-Path $PSScriptRoot 'dist') -Force
}
Get-Item -LiteralPath "$Dest\DefectLax.dll" | Format-Table FullName,Length

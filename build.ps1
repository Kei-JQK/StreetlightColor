param(
  [string]$GameDir = '',
  [string]$Source = 'Plugin.cs',
  [string]$Name = 'StreetlightColor',
  [string]$DeployDir = 'StreetlightColor',
  [switch]$Deploy
)
$ErrorActionPreference = 'Stop'

function Find-GameDir {
  if ($GameDir -and (Test-Path (Join-Path $GameDir 'TheLongDrive.exe'))) { return $GameDir }
  $candidates = @()
  $candidates += 'F:\app\steam\steamapps\common\The Long Drive'
  try {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction Stop).SteamPath
    if ($steam) {
      $steam = $steam -replace '/', '\'
      $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
      if (Test-Path $vdf) {
        foreach ($m in [regex]::Matches((Get-Content -Raw $vdf), '"path"\s+"([^"]+)"')) {
          $candidates += (Join-Path ($m.Groups[1].Value -replace '\\\\', '\') 'steamapps\common\The Long Drive')
        }
      }
    }
  } catch { }
  foreach ($c in $candidates) { if ($c -and (Test-Path (Join-Path $c 'TheLongDrive.exe'))) { return $c } }
  throw 'The Long Drive not found. Pass -GameDir "path\to\The Long Drive".'
}

$game = Find-GameDir
"game: $game"
$managed = Join-Path $game 'TheLongDrive_Data\Managed'
$core = Join-Path $game 'BepInEx\core'
if (-not (Test-Path (Join-Path $core 'BepInEx.dll'))) { throw "BepInEx not found in $core" }

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe (the .NET Framework compiler) was not found.' }

$out = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$dll = Join-Path $out ($Name + '.dll')
$src = Join-Path $PSScriptRoot $Source
if (-not (Test-Path $src)) { throw "source not found: $src" }

$refs = @(
  (Join-Path $managed 'mscorlib.dll'),
  (Join-Path $managed 'netstandard.dll'),
  (Join-Path $managed 'System.Core.dll'),
  (Join-Path $managed 'Assembly-CSharp.dll'),
  (Join-Path $managed 'UnityEngine.dll'),
  (Join-Path $managed 'UnityEngine.CoreModule.dll'),
  (Join-Path $managed 'UnityEngine.PhysicsModule.dll')
)
$refs += (Join-Path $core 'BepInEx.dll')
foreach ($r in $refs) { if (-not (Test-Path $r)) { throw "missing reference: $r" } }

$args = @('/target:library', '/platform:anycpu', '/optimize+', '/nologo', '/warn:4', '/nostdlib+', '/noconfig', "/out:$dll")
foreach ($r in $refs) { $args += "/r:$r" }
$args += $src

& $csc $args
if ($LASTEXITCODE -ne 0) { throw "compile failed ($LASTEXITCODE)" }
"built: $dll  ({0:N0} bytes)" -f (Get-Item $dll).Length

if ($Deploy) {
  $dst = Join-Path $game ('BepInEx\plugins\' + $DeployDir)
  New-Item -ItemType Directory -Force -Path $dst | Out-Null
  Copy-Item $dll $dst -Force
  "deployed: $dst\$Name.dll"
}

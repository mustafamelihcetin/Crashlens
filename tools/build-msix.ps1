# Builds the Microsoft Store package (MSIX) for upload to Partner Center. The Store signs it.
# IdentityName must match Partner Center › Crashlens – Blue Screen & Crash Analyzer › Product identity once the name is reserved.
# Needs makeappx.exe: Windows SDK, or the Microsoft.Windows.SDK.BuildTools NuGet package (pass -MakeAppx).
# Output: artifacts\Crashlens-<version>.msix
param([string]$IdentityName = "Malthen.CrashlensBlueScreenCrashAnalyzer", [string]$MakeAppx = "")
$ErrorActionPreference = "Stop"
$root = Resolve-Path "$PSScriptRoot\.."
$Version = ([xml](Get-Content "$root\src\Crashlens\Crashlens.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$stage = Join-Path $root "artifacts\msix"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
dotnet publish "$root\src\Crashlens\Crashlens.csproj" -c Release -r win-x64 --self-contained true `
    -p:PublishReadyToRun=true -p:DebugType=none -p:SatelliteResourceLanguages=en%3Btr -p:Version=$Version -o $stage
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

# Tile and logo images from the largest frame of the app icon.
New-Item -ItemType Directory -Force "$stage\Assets" | Out-Null
Add-Type -AssemblyName System.Drawing
$icon = New-Object System.Drawing.Icon "$root\src\Crashlens\Assets\crashlens.ico", 256, 256
$src = $icon.ToBitmap()
foreach ($a in @(@("StoreLogo", 50, 50), @("Square44x44Logo", 44, 44), @("Square150x150Logo", 150, 150), @("Wide310x150Logo", 310, 150))) {
    $bmp = New-Object System.Drawing.Bitmap $a[1], $a[2]
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.InterpolationMode = "HighQualityBicubic"
    $s = [Math]::Min($a[1], $a[2]) * 0.8; $g.DrawImage($src, ($a[1] - $s) / 2, ($a[2] - $s) / 2, $s, $s); $g.Dispose()
    $bmp.Save("$stage\Assets\$($a[0]).png", [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}
$src.Dispose(); $icon.Dispose()

(Get-Content "$root\store\AppxManifest.xml" -Raw).Replace('$VERSION$', "$Version.0").Replace('$IDENTITY$', $IdentityName) | Set-Content "$stage\AppxManifest.xml" -Encoding utf8

if (-not $MakeAppx) {
    $MakeAppx = @(Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe", "$env:USERPROFILE\tools-sdk\bt\bin\*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1).FullName
}
if (-not $MakeAppx) { throw "makeappx.exe not found" }
$out = Join-Path $root "artifacts\Crashlens-$Version.msix"
& $MakeAppx pack /o /d $stage /p $out
if ($LASTEXITCODE -ne 0) { throw "makeappx failed" }
Get-ChildItem $out

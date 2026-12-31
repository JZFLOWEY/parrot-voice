$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$fwRoot = Join-Path $env:WINDIR "Microsoft.NET\Framework64"
$fwDir = Get-ChildItem $fwRoot -Directory -Filter "v4.*" -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
if (-not $fwDir) {
    throw "未在 $fwRoot 找到 .NET Framework 4.x（Windows 10/11 默认内置）"
}
$csc = Join-Path $fwDir.FullName "csc.exe"
$wpf = Join-Path $fwDir.FullName "WPF"
$outExe = Join-Path $root "鹦鹉语音助手.exe"
$icoPath = Join-Path $root "parrot.ico"

if (-not (Test-Path $csc)) {
    throw "未找到 C# 编译器: $csc"
}

# Generate crisp parrot.ico using System.Drawing
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap 64, 64
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)
$bodyBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(7, 193, 96))
$g.FillEllipse($bodyBrush, 4, 4, 56, 56)
$wingBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(85, 255, 255, 255))
$g.FillPie($wingBrush, 8, 10, 48, 48, 110, 130)
$beakPts = [System.Drawing.PointF[]]@(
    (New-Object System.Drawing.PointF 40, 22),
    (New-Object System.Drawing.PointF 61, 32),
    (New-Object System.Drawing.PointF 42, 43)
)
$beakBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 196, 46))
$g.FillPolygon($beakBrush, $beakPts)
$g.FillEllipse([System.Drawing.Brushes]::White, 27, 17, 14, 14)
$g.FillEllipse([System.Drawing.Brushes]::Black, 31, 20, 7, 7)
$g.Dispose()

# Write minimal PNG-in-ICO file
$msPng = New-Object System.IO.MemoryStream
$bmp.Save($msPng, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $msPng.ToArray()
$msPng.Dispose()
$bmp.Dispose()

$fs = [System.IO.File]::Open($icoPath, [System.IO.FileMode]::Create)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]1)
$bw.Write([Byte]64)
$bw.Write([Byte]64)
$bw.Write([Byte]0)
$bw.Write([Byte]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]32)
$bw.Write([UInt32]$pngBytes.Length)
$bw.Write([UInt32]22)
$bw.Write($pngBytes)
$bw.Dispose()
$fs.Dispose()

$sources = @(
    (Join-Path $root "src\Models.cs"),
    (Join-Path $root "src\VoiceDsp.cs"),
    (Join-Path $root "src\AudioEngine.cs"),
    (Join-Path $root "src\MenuOcr.cs"),
    (Join-Path $root "src\ClientDetector.cs"),
    (Join-Path $root "src\ClientSender.cs"),
    (Join-Path $root "src\GluedMenuForm.cs"),
    (Join-Path $root "src\CaptureHudForm.cs"),
    (Join-Path $root "src\ParrotPanelForm.cs"),
    (Join-Path $root "src\SettingsForm.cs"),
    (Join-Path $root "src\Program.cs")
)

$winmdDir = Join-Path $env:WINDIR "System32\WinMetadata"
$argsList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/platform:x64",
    "/win32icon:$icoPath",
    "/out:$outExe",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Web.Extensions.dll",
    "/r:System.Runtime.dll",
    "/r:$wpf\WindowsBase.dll",
    "/r:$wpf\UIAutomationClient.dll",
    "/r:$wpf\UIAutomationTypes.dll",
    "/r:$winmdDir\Windows.Foundation.winmd",
    "/r:$winmdDir\Windows.Globalization.winmd",
    "/r:$winmdDir\Windows.Graphics.winmd",
    "/r:$winmdDir\Windows.Media.winmd",
    "/r:$winmdDir\Windows.Storage.winmd"
) + $sources

Write-Host "正在编译 $outExe ..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码: $LASTEXITCODE"
}
Write-Host "编译成功: $outExe ($((Get-Item $outExe).Length) bytes)"

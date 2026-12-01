param([switch]$Smoke)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'Требуется .NET Framework 4.8 для Windows x64.'
}

$source = Join-Path $PSScriptRoot 'src'
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$exe = Join-Path $dist 'DesktopStudio.exe'
$icon = Join-Path $PSScriptRoot 'assets\DesktopStudio.ico'
$manifest = Join-Path $source 'app.manifest'
$resources = 'Studio.xaml', 'DockSearch.xaml', 'GlassMotion.ps' |
    ForEach-Object { '/resource:' + (Join-Path $source $_) + ',' + $_ }
$references = 'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll',
    'System.Xaml.dll', 'Accessibility.dll', 'System.Drawing.dll', 'System.Data.dll',
    'System.Web.Extensions.dll', 'Microsoft.CSharp.dll' |
    ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$sources = Get-ChildItem -LiteralPath $source -File -Filter '*.cs' | Select-Object -ExpandProperty FullName
& $compiler /nologo /utf8output /target:winexe /optimize+ "/out:$exe" "/win32manifest:$manifest" "/win32icon:$icon" @resources @references @sources
if ($LASTEXITCODE -ne 0) { throw "Сборка завершилась с кодом $LASTEXITCODE." }
Write-Output $exe

if ($Smoke) {
    $artifacts = Join-Path $PSScriptRoot 'artifacts'
    New-Item -ItemType Directory -Path $artifacts -Force | Out-Null
    foreach ($mode in 'Blue', 'White', 'Black', 'Compact') {
        $report = Join-Path $artifacts "$mode.txt"
        $preview = Join-Path $artifacts "$mode.png"
        $iconPreview = Join-Path $artifacts "$mode.ico"
        $dock = Join-Path $artifacts "Dock-$mode.png"
        $arguments = '--smoke', ('"{0}"' -f $report), ('"{0}"' -f $preview),
            ('"{0}"' -f $iconPreview), $mode, ('"{0}"' -f $dock)
        $process = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
        $result = Get-Content -LiteralPath $report -Raw
        if ($process.ExitCode -ne 0) { throw "$mode — $result" }
        Write-Output "$mode — $($result.Trim())"
    }
}
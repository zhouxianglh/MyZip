# MyZip build script
# Uses the inbox .NET Framework 4.x C# compiler. No Visual Studio / .NET SDK required.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) { throw 'csc.exe (.NET Framework 4.x compiler) not found.' }

$fw  = Split-Path $csc
$wpf = Join-Path $fw 'WPF'

function Find-Ref([string]$name) {
    $candidates = @(
        (Join-Path $wpf $name),
        (Join-Path $fw  $name)
    )
    foreach ($p in $candidates) { if (Test-Path $p) { return $p } }

    $raRoots = @(
        "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework",
        "$env:ProgramFiles\Reference Assemblies\Microsoft\Framework\.NETFramework"
    )
    foreach ($ra in $raRoots) {
        if (Test-Path $ra) {
            $hit = Get-ChildItem -Path $ra -Recurse -Filter $name -ErrorAction SilentlyContinue |
                   Sort-Object FullName -Descending | Select-Object -First 1
            if ($hit) { return $hit.FullName }
        }
    }
    $gac = Join-Path $env:WINDIR 'Microsoft.NET\assembly'
    if (Test-Path $gac) {
        $hit = Get-ChildItem -Path $gac -Recurse -Filter $name -ErrorAction SilentlyContinue |
               Select-Object -First 1
        if ($hit) { return $hit.FullName }
    }
    throw "Missing assembly reference: $name"
}

$refNames = @(
    'PresentationFramework.dll',
    'PresentationCore.dll',
    'WindowsBase.dll',
    'System.Xaml.dll',
    'System.dll',
    'System.Core.dll',
    'System.Xml.dll',
    'System.Drawing.dll',
    'System.Windows.Forms.dll'
)

New-Item -ItemType Directory -Force -Path (Join-Path $root 'dist') | Out-Null

$src  = Join-Path $root 'src\MyZipApp.cs'
$xaml = Join-Path $root 'src\Styles.xaml'
$ico  = Join-Path $root 'assets\app.ico'
$mani = Join-Path $root 'app.manifest'
$out  = Join-Path $root 'dist\MyZip.exe'
$rsp  = Join-Path $root 'build.rsp'

$lines = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/codepage:65001',
    ('/win32manifest:"' + $mani + '"'),
    ('/win32icon:"' + $ico + '"'),
    ('/resource:"' + $xaml + '",MyZip.Styles.xaml'),
    ('/resource:"' + $ico + '",MyZip.app.ico'),
    ('/out:"' + $out + '"'),
    ('"' + $src + '"')
)
foreach ($n in $refNames) {
    $rp = Find-Ref $n
    $lines += ('/reference:"' + $rp + '"')
}

# Response file must be ASCII/UTF-8 without BOM issues; paths here are system paths.
$lines | Set-Content -Path $rsp -Encoding ASCII

Write-Host 'Building MyZip ...' -ForegroundColor Cyan
& $csc "@$rsp"
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }

Copy-Item (Join-Path $root 'app.config') (Join-Path $root 'dist\MyZip.exe.config') -Force
Write-Host ("Build OK: " + $out) -ForegroundColor Green

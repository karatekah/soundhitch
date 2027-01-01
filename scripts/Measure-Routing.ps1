param(
    [ValidateSet('v1.0.0', 'v1.0.7', 'v1.0.8', 'current')][string]$Revision = 'current',
    [ValidateRange(5, 300)][int]$Seconds = 25,
    [string]$Dotnet = 'dotnet',
    [string]$VerifyOutput
)

# The default benchmark never writes audio preferences. The opt-in live check
# can change only its own disposable player, never the user's tray instance.
$ErrorActionPreference = 'Stop'
if ($VerifyOutput -and $Revision -ne 'current') { throw 'Live verification requires the current checkout.' }
$root = Split-Path $PSScriptRoot
$buildRoot = Join-Path $root 'src/SoundHitch/bin'
$work = Join-Path $buildRoot ("measure-" + [guid]::NewGuid().ToString("N"))
$src = Join-Path $work 'src/SoundHitch'
New-Item -ItemType Directory -Path $work | Out-Null
if ($Revision -eq 'current') {
    New-Item -ItemType Directory -Path $src | Out-Null
    Copy-Item "$root/src/SoundHitch/*.cs","$root/src/SoundHitch/SoundHitch.csproj" -Destination $src
    Copy-Item "$root/src/SoundHitch/Assets" -Destination $src -Recurse
} else {
    git -C $root archive $Revision --format=zip "--output=$work/source.zip" src/SoundHitch
    if ($LASTEXITCODE) { throw "Cannot export $Revision" }
    Expand-Archive -LiteralPath "$work/source.zip" -DestinationPath $work
}
function Edit-ProbeSource($file, $pattern, $replacement) {
    $path = Join-Path $src $file
    $source = Get-Content -LiteralPath $path -Raw -Encoding utf8
    if ($source -notmatch $pattern) { throw "Unsupported source in $file" }
    ($source -replace $pattern, $replacement) | Set-Content -LiteralPath $path -Encoding utf8
}
if ($VerifyOutput) {
    $entry = 'SoundHitch.LiveRouting'
    Copy-Item "$PSScriptRoot/LiveRouting.cs" -Destination $src
} else {
    $entry = 'SoundHitch.RoutingBenchmark'
    Edit-ProbeSource 'OutputSettings.cs' 'Environment\.GetFolderPath\(Environment\.SpecialFolder\.LocalApplicationData\)' 'AppContext.BaseDirectory'
    Edit-ProbeSource 'DesktopRouter.cs' '(?m)^\s+Apply\(path, [^\r\n]+(target(?:\.Value)?)\.EndpointId\);' ' RoutingBenchmark.Decision(path, $1.DisplayKey);'
    Edit-ProbeSource 'DesktopRouter.cs' 'private void Apply\(' 'private void DisabledApply('
    Edit-ProbeSource 'AudioSessions.cs' 'return sessions;' 'RoutingBenchmark.Sample(sessions); return sessions;'
    Edit-ProbeSource 'TrayApplication.cs' 'sealed class TrayApplication' 'sealed partial class TrayApplication'
    Edit-ProbeSource 'TrayApplication.cs' 'icon\.Visible = true;' 'icon.Visible = false;'
    Copy-Item "$PSScriptRoot/RoutingBenchmark.cs" -Destination $src
    if ($Revision -eq 'v1.0.0') {
        Edit-ProbeSource 'RoutingBenchmark.cs' 'new TrayApplication\(true\)' 'new TrayApplication()'
    }
}
& $Dotnet build "$src/SoundHitch.csproj" -c Release "-p:StartupObject=$entry" -p:NuGetAudit=false --nologo
if ($LASTEXITCODE) { throw 'Benchmark build failed' }
$bin = "$src/bin/Release/net10.0-windows"
$previousRoot = $env:DOTNET_ROOT
try {
    $env:DOTNET_ROOT = Split-Path (Get-Command $Dotnet).Source
    if ($VerifyOutput) {
        & "$bin/SoundHitch.exe" --verify-output $VerifyOutput
    } else {
        & "$bin/SoundHitch.exe" $Revision $Seconds
    }
    if ($LASTEXITCODE) { throw 'Routing check failed' }
} finally {
    $env:DOTNET_ROOT = $previousRoot
}
$generated = (Resolve-Path -LiteralPath $work).Path
if ((Split-Path -Parent $generated) -eq (Resolve-Path -LiteralPath $buildRoot).Path -and
    (Split-Path -Leaf $generated) -match '^measure-[0-9a-f]{32}$') {
    Remove-Item -LiteralPath $generated -Force -Recurse
}

$ErrorActionPreference='Stop'
$a=Join-Path $PSScriptRoot '../artifacts/app'
[void][Reflection.Assembly]::LoadFrom("$a\Liqvessa.Core.dll")
[void][Reflection.Assembly]::LoadFrom("$a\Liqvessa.Runtime.dll")
$p=[Liqvessa.Core.ThemeProfile]::new()
$p.Material.Enabled=$true
$p.Material.AllowCaptureExclusion=$true
$p.WindowGlass.Enabled=$true
$p.WindowGlass.SystemBlur=$false
$p.WindowRadius=21
"Client in this Windows session: $([Liqvessa.Runtime.CaptureSafety]::AnyDeskPresent)"
$env:AURELIS_DATA_DIR=Join-Path (Resolve-Path "$PSScriptRoot/../artifacts") ('remote-'+[guid]::NewGuid().ToString('N'))
$env:AURELIS_SHELL_DISABLED='1'
$env:AURELIS_TEST_CAPTURE_POLICY='1'
New-Item $env:AURELIS_DATA_DIR -ItemType Directory|Out-Null
if([Liqvessa.Core.ProfileStore]::Root -ne $env:AURELIS_DATA_DIR){throw 'Isolation failed'}
foreach($mode in 'local','anydesk','blocked','local'){
    Set-Content "$env:AURELIS_DATA_DIR\capture-test-mode.txt" $mode
    [Liqvessa.Runtime.LocalWorkPreference]::RefreshLease($true)
    $v=[Liqvessa.Runtime.CaptureSafety]::Normalize($p)
    if($v.Material.Enabled -ne ($mode -eq 'local') -or $v.WindowGlass.SystemBlur -ne ($mode -ne 'local') -or $v.WindowRadius -ne 21 -or [Liqvessa.Runtime.LocalCaptureSession]::IsConfirmed -ne ($mode -eq 'local')){throw "wrong mode $mode"}
    if(!$p.Material.Enabled -or $p.WindowGlass.SystemBlur){throw 'profile changed'}
    "PASS $mode live=$($v.Material.Enabled) systemBlur=$($v.WindowGlass.SystemBlur) radius=$($v.WindowRadius)"
}
[Liqvessa.Runtime.LocalCaptureSession]::End()
$p.Material.AllowCaptureExclusion=$false
if([Liqvessa.Runtime.CaptureSafety]::Normalize($p).Material.Enabled){throw 'Permission ignored'}
'PASS disabled capture stays disabled'

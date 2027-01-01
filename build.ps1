#requires -Version 7.4
param([switch]$Installer)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Build on Windows x64.'
}
$tools = @('dotnet.exe', 'clang.exe', 'clang++.exe', 'llvm-windres.exe')
if ($Installer) { $tools += 'ISCC.exe' }
Get-Command -Name $tools -CommandType Application | Out-Null
if ((& clang++.exe -dumpmachine) -notlike 'x86_64-*-windows-gnu') {
    throw 'Place x64 llvm-mingw first on PATH.'
}

$out = Join-Path $PSScriptRoot 'artifacts/native'
$app = Join-Path $PSScriptRoot 'artifacts/app'
# Start with an empty payload so a previous build cannot ship extra files.
if ((Test-Path $app) -or (Test-Path $out)) { throw 'Move or remove artifacts before rebuilding.' }
New-Item $out -ItemType Directory | Out-Null
New-Item $app -ItemType Directory | Out-Null

Push-Location "$PSScriptRoot/src/Liqvessa.Studio/Assets"
try {
    & clang++.exe -std=c++20 -static BuildPrism.cpp -ld3dcompiler_47 -o "$out/BuildPrism.exe"
    & "$out/BuildPrism.exe"
} finally { Pop-Location }

Push-Location "$PSScriptRoot/native"
try {
    $flags=@('-std=c++20','-fms-extensions','-O2','-DUNICODE','-D_UNICODE','-DWIN32_LEAN_AND_MEAN','-DNOMINMAX','-static','-Wno-dll-attribute-on-redeclaration')
    & llvm-windres.exe -I . -i Liqvessa.rc -O coff -o "$out\icon.o"
    $ico="$out\icon.o"
    & clang++.exe @flags -shared Engine.cpp -o "$out\Liqvessa.Engine.dll" "-Wl,--out-implib,$out\libLiqvessa.Engine.dll.a" -ldwmapi -ladvapi32 -luser32 -lgdi32
    & clang++.exe @flags -municode -mwindows Preview.cpp $ico -o "$out\Liqvessa.Preview.exe" "$out\libLiqvessa.Engine.dll.a" -ldwmapi -lgdi32 -luser32 -lole32
    & clang++.exe @flags -municode UninstallCleanup.cpp $ico -o "$out\Liqvessa.UninstallCleanup.exe" -ladvapi32 -lole32 -loleaut32 -ltaskschd -luuid -lshell32
    & clang++.exe @flags -shared ShellBridge.cpp -o "$out\Liqvessa.ShellBridge.dll" -lole32 -loleaut32 -luuid -luser32 -lruntimeobject
    & clang++.exe @flags -municode ShellControl.cpp $ico -o "$out\Liqvessa.ShellControl.exe" -lole32 -luuid -luser32
    $objects=foreach($unit in 'buffer','hook','trampoline','hde/hde64'){
        $object="$out\$(Split-Path $unit -Leaf).o"
        & clang.exe -O2 -c "third_party/minhook/src/$unit.c" -o $object
        $object
    }
    & clang++.exe @flags -shared ExplorerBridge.cpp @objects -o "$out\Liqvessa.ExplorerBridge.dll" -ldwmapi -luxtheme -lcomctl32 -lgdi32 -lmsimg32 -luser32 -lole32 -lruntimeobject -lCoreMessaging
    & clang++.exe @flags -shared ExplorerXaml.cpp -o "$out\Liqvessa.ExplorerXaml.dll" -lole32 -loleaut32 -luuid -luser32 -lruntimeobject -ladvapi32
    & clang++.exe @flags -municode ExplorerControl.cpp $ico -o "$out\Liqvessa.ExplorerControl.exe" -luser32 -ladvapi32
    $libs=@('-ld3d11','-ldxgi','-ld3dcompiler_47','-ldcomp','-ld2d1','-ldwrite','-lole32','-luuid','-luser32','-lshell32','-lgdi32','-lruntimeobject','-ldwmapi')
    & clang++.exe @flags -shared -DAURELIS_RENDER_DLL MaterialLab/Main.cpp -o "$out\Liqvessa.GlassRender.dll" @libs
    & clang++.exe @flags -municode -mwindows MaterialLab/Main.cpp $ico -o "$out\Liqvessa.MaterialLab.exe" @libs
    Copy-Item MaterialLab/Glass.hlsl $out
    $p=Start-Process "$out\Liqvessa.MaterialLab.exe" -ArgumentList '--compile-shaders' -WindowStyle Hidden -Wait -PassThru
    if($p.ExitCode){throw 'shader compilation'}
} finally { Pop-Location }

Push-Location $PSScriptRoot
try {
    foreach ($project in 'Liqvessa.Agent', 'Liqvessa.Studio') {
        & dotnet.exe publish "src/$project/$project.csproj" -p:Platform=x64 -c Release -r win-x64 `
            --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $app
    }
    Copy-Item "$out/Liqvessa.*.exe","$out/Liqvessa.*.dll","$out/Glass.*.cso" -Destination $app
    Copy-Item native/third_party/minhook/LICENSE.txt "$app/MinHook-LICENSE.txt"
    Copy-Item LICENSE "$app/Liqvessa-LICENSE.txt"
    foreach ($file in 'Liqvessa.Studio.exe','Liqvessa.Studio.pri','Liqvessa.Agent.exe','Assets/Prism.cso',
        'Liqvessa.GlassRender.dll','Glass.VS.cso','Glass.PS.cso','Glass.LumaPS.cso','Glass.ScenePS.cso') {
        if (!(Test-Path "$app/$file" -PathType Leaf)) { throw "Missing $file" }
    }
    if (Get-ChildItem $app -Filter *.pdb -Recurse) { throw 'Unexpected debug files in the installer payload.' }
    if ($Installer) {
        $version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
        & ISCC.exe /Qp "/DAppDirectory=$app" "/DOutputDirectory=$PSScriptRoot\artifacts" `
            "/DAppVersion=$version" "/DPayloadVersion=$version" installer/LiqvessaStudio.iss
    }
} finally { Pop-Location }

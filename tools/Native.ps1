# SPDX-License-Identifier: MPL-2.0
# Use -Kit to point to GodotSharp/Dn2Cpp in the Windows Godot 4.7.2-dn2cpp.19.5 distribution.
param(
    [Parameter(Mandatory)]
    [string]$Kit,
    [switch]$Web,
    [int]$Jobs = 10
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location (Split-Path -Parent $PSScriptRoot)
$Kit = (Resolve-Path -LiteralPath $Kit).Path
$manifest = Get-Content "$Kit/manifest.json" -Raw | ConvertFrom-Json
if ($manifest.dn2cpp_commit -ne 'ddefa488224be2b202e7188b2917b10f57d88d8d' -or
    $manifest.content_hash -ne 'b7ce90208cc96ee5cd07c61a833ccccb793ed3953dfc98448459b038e91b2204' -or
    !(Get-Content "$Kit/../../RELEASE.txt").Contains('release=4.7.2-dn2cpp.19.5')) {
    throw 'Expected the Windows Godot 4.7.2-dn2cpp.19.5 kit'
}
New-Item -ItemType Directory -Force tmp,artifacts | Out-Null
$env:TMP = "$PWD\tmp"
$env:TEMP = $env:TMP
Copy-Item "$Kit/manifest.json" artifacts/kit-manifest.json
Copy-Item "$Kit/../../RELEASE.txt" artifacts/kit-release.txt
$target = if ($Web) { 'web' } else { 'host' }
$core = if ($Web) { $manifest.corelib_cross } else { $manifest.corelib }
$extra = @()
if ($Web) {
    $em = "$Kit/emsdk"
    $env:PYTHONDONTWRITEBYTECODE = '1'
    $env:PATH = "$em/emscripten;$em/python;$em/node;$em/bin;$env:PATH"
    $env:EMSDK_PYTHON = "$em/python/python.exe"
    $env:EM_CONFIG = "$PWD/tmp/emscripten.cfg"
    $env:EM_CACHE = "$PWD/tmp/emcache"
    if (!(Test-Path $env:EM_CACHE)) {
        Copy-Item "$em/emscripten/cache" $env:EM_CACHE -Recurse
    }
    $cfg = Get-Content "$em/emscripten/.emscripten" -Raw
    $cfg.Replace('$CFGDIR/..', $em.Replace('\','/')).Replace('$CFGDIR/cache', $env:EM_CACHE.Replace('\','/')) |
        Set-Content $env:EM_CONFIG
    $extra = @("-DCMAKE_TOOLCHAIN_FILE=$em/emscripten/cmake/Modules/Platform/Emscripten.cmake", '-DDN2CPP_WASM_SIMD=ON')
} else {
    $vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest `
        -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    Import-Module "$vs/Common7/Tools/Microsoft.VisualStudio.DevShell.dll"
    Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64' | Out-Null
    # Re-emitting types can leave a stale MSVC PCH in incremental Ninja builds.
    $extra = @('-DCMAKE_DISABLE_PRECOMPILE_HEADERS=ON')
}

dotnet build smoke -c Release --artifacts-path tmp/native-managed
$app = 'tmp/native-managed/bin/Smoke/release'
dotnet "$app/Smoke.dll" | Tee-Object artifacts/managed-smoke.log
$gen = "$PWD/tmp/$target-gen"
$build = "tmp/native-$target"
& "$Kit/bin/dn2cpp.exe" "$app/Smoke.dll" -r "$Kit/$core" -r "$app/MapSynth.dll" --auto-ref -o $gen 2>&1 |
    Tee-Object "artifacts/$target-emit.log"
if ((Get-Content "$gen/generated-fp-mode.txt" -Raw).Trim() -ne 'strict' -or
    !(Test-Path "$gen/generated_hot.cpp")) { throw 'Unexpected native optimization mode' }
cmake -G Ninja -S "$Kit/runtime" -B $build -DCMAKE_BUILD_TYPE=Release "-DDN2CPP_APP_DIR=$gen" `
    -DDN2CPP_APP_NAME=Smoke @extra 2>&1 | Tee-Object "artifacts/$target-config.log"
cmake --build $build --parallel $Jobs 2>&1 | Tee-Object "artifacts/$target-build.log" | Select-Object -Last 4
New-Item -ItemType Directory -Force "artifacts/$target" | Out-Null
if ($Web) {
    Copy-Item -LiteralPath "$build/Smoke.js","$build/Smoke.wasm" -Destination artifacts/web
    & "$em/node/node.exe" artifacts/web/Smoke.js | Tee-Object artifacts/web-smoke.log
} else {
    Copy-Item -LiteralPath "$build/Smoke.exe" -Destination artifacts/host
    & ./artifacts/host/Smoke.exe | Tee-Object artifacts/host-smoke.log
    & ./artifacts/host/Smoke.exe bench | Tee-Object artifacts/host-bench.log
}
$expected = Get-Content artifacts/managed-smoke.log
$actual = Get-Content "artifacts/$target-smoke.log"
if ($actual.Count -ne 5 -or ($expected -join '|') -ne ($actual -join '|')) {
    throw "$target smoke differs from .NET"
}
Write-Output "$target smoke matches .NET"

# SPDX-License-Identifier: MPL-2.0
# Run from the project root in PowerShell 7. Rust >= 1.95 (MSVC) is required.
param([switch]$Benchmark)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location (Split-Path -Parent $PSScriptRoot)
$pin = '2c8be180657b053fc8b63aac1c7341d3ec8683d2'
$upstream = 'tmp/Mapsynth'
New-Item -ItemType Directory -Force tmp,artifacts | Out-Null
$env:TMP = "$PWD\tmp"
$env:TEMP = $env:TMP
if (Test-Path 'tmp/cargo/bin/cargo.exe') {
    $env:RUSTUP_HOME = "$PWD\tmp\rustup"
    $env:CARGO_HOME = "$PWD\tmp\cargo"
    $env:PATH = "$env:CARGO_HOME\bin;$env:PATH"
}

if (!(Test-Path $upstream)) {
    git init -q $upstream
    git -C $upstream remote add origin https://github.com/xirtus/Mapsynth.git
    git -C $upstream sparse-checkout set src fits presets examples
    git -C $upstream fetch --depth=1 --filter=blob:none origin $pin
    git -C $upstream checkout --detach $pin
}
if ((git -C $upstream rev-parse HEAD) -ne $pin -or (git -C $upstream status --porcelain)) {
    throw "Expected an unmodified $pin in $upstream"
}
$pin | Set-Content artifacts/upstream.txt
rustc -Vv | Add-Content artifacts/upstream.txt

function Build-Reference([string]$Source, [string]$Name) {
    $release = "$Source/target/release"
    cargo build --locked --release --lib --manifest-path "$Source/Cargo.toml" --target-dir "$Source/target"
    rustc --edition=2024 -O tools/reference.rs --extern "mapsynth=$release/libmapsynth.rlib" `
        -L "dependency=$release/deps" -o "tmp/$Name.exe"
}

Build-Reference $upstream 'reference'
& ./tmp/reference.exe artifacts/reference | Tee-Object artifacts/rust-reference.log
foreach ($file in Get-ChildItem tests/fixtures -File) {
    if ((Get-FileHash $file.FullName).Hash -ne (Get-FileHash "artifacts/reference/$($file.Name)").Hash) {
        throw "Fixture differs from reference: $($file.Name)"
    }
}
dotnet build tests -c Release --artifacts-path tmp/checked -p:CheckForOverflowUnderflow=true
dotnet tmp/checked/bin/Verify/release/Verify.dll artifacts/reference |
    Tee-Object artifacts/compare.log

if (!$Benchmark) { return }

# Keep the original checkout and its build intact. Only replace par_rows in
# the comparison copy, and compare every output before reporting its times.
$serial = "tmp/serial-$([guid]::NewGuid().ToString('N').Substring(0,8))"
New-Item -ItemType Directory $serial | Out-Null
foreach ($item in 'src','fits','presets','examples','build.rs','Cargo.toml','Cargo.lock','LICENSE') {
    Copy-Item -LiteralPath "$upstream/$item" -Destination $serial -Recurse
}
$path = "$serial/src/field.rs"
$text = Get-Content -LiteralPath $path -Raw
$start = $text.IndexOf('    let threads =')
$end = $text.IndexOf('/// An ')
if ($start -lt 0 -or $end -le $start) { throw 'Unexpected par_rows source' }
$body = "    for (i, row) in data.chunks_mut(n).enumerate() { f(i, row); }`n}`n`n"
Set-Content -LiteralPath $path -NoNewline -Value ($text.Substring(0,$start) + $body + $text.Substring($end))
$PSNativeCommandUseErrorActionPreference = $false
git diff --no-index "$upstream/src/field.rs" $path | Set-Content artifacts/serial.patch
if ($LASTEXITCODE -ne 1) { throw 'Expected only a row dispatch change' }
$PSNativeCommandUseErrorActionPreference = $true
Build-Reference $serial 'serial-ref'
& ./tmp/serial-ref.exe "$serial/check" | Out-Null
foreach ($file in Get-ChildItem "$serial/check" -File) {
    if ((Get-FileHash $file.FullName).Hash -ne (Get-FileHash "artifacts/reference/$($file.Name)").Hash) {
        throw "Serial Rust output differs: $($file.Name)"
    }
}
'Serial Rust outputs match upstream' | Tee-Object artifacts/serial-check.log
& ./tmp/reference.exe bench | Tee-Object artifacts/rust-bench.log
& ./tmp/serial-ref.exe bench | Tee-Object artifacts/rust-serial.log

$env:DOTNET_TieredCompilation = '0'
foreach ($variant in 'baseline','optimized') {
    $base = $variant -eq 'baseline'
    dotnet build smoke -c Release --artifacts-path "tmp/$variant" "-p:MapSynthBaseline=$base"
    $dll = "tmp/$variant/bin/Smoke/release/Smoke.dll"
    dotnet $dll | Tee-Object "artifacts/$variant-smoke.log"
    dotnet $dll bench | Tee-Object "artifacts/$variant-bench.log"
}
if (Compare-Object (Get-Content artifacts/baseline-smoke.log) (Get-Content artifacts/optimized-smoke.log)) {
    throw 'Bench variants failed the digest comparison'
}

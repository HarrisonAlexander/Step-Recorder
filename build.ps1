# Builds steprec.exe and puts it in the standalone app folder (app\) and in the skill (skill\step-recorder\bin).
#   .\build.ps1                      test, then build both copies (needs the .NET 9 Desktop Runtime to run)
#   .\build.ps1 -SelfContained       one exe with the .NET runtime inside: runs on any Windows 10/11 x64 PC
#   .\build.ps1 -Sign -CertThumbprint <sha1> [-TimestampUrl url]
#                                    Authenticode-sign the exe (keyboard/mouse hooks in an unsigned exe
#                                    are what endpoint protection blocks first)
#   .\build.ps1 -Install             also install the skill into ~\.claude\skills\step-recorder
#   .\build.ps1 -WithModel           also put the speech model (148 MB) in app\models, so narration is
#                                    transcribed on PCs without internet (copy the folder with the exe)
#   .\build.ps1 -SkipTests
# A running copy locks its exe: exit the Step Recorder app (tray icon > Exit) before building or installing.
param(
    [switch]$Install,
    [switch]$SelfContained,
    [switch]$Sign,
    [string]$CertThumbprint,
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [switch]$WithModel,
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

if (-not $SkipTests) {
    dotnet test (Join-Path $root 'tests\StepRecorder.Tests') -c Release --nologo -v q
    if ($LASTEXITCODE) { throw "tests failed (use -SkipTests to build anyway)" }
}

$out = Join-Path $env:TEMP 'steprec-build'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
$sc = if ($SelfContained) { 'true' } else { 'false' }
$extra = @()
if ($SelfContained) { $extra += '-p:EnableCompressionInSingleFile=true' }
dotnet publish (Join-Path $root 'src\StepRecorder') -c Release -r win-x64 --self-contained $sc `
    -p:PublishSingleFile=true -p:DebugType=none -p:IncludeNativeLibrariesForSelfExtract=true @extra -o $out
if ($LASTEXITCODE) { throw "build failed" }
$exe = Join-Path $out 'steprec.exe'

if ($Sign) {
    if (-not $CertThumbprint) { throw "-Sign needs -CertThumbprint (the code-signing certificate in your certificate store)" }
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $signtool) { throw "signtool.exe not found: install the Windows SDK" }
    & $signtool.FullName sign /sha1 $CertThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $exe
    if ($LASTEXITCODE) { throw "signing failed" }
    & $signtool.FullName verify /pa $exe | Out-Null
    if ($LASTEXITCODE) { throw "signature did not verify" }
    "signed $exe"
}

$targets = @((Join-Path $root 'app'), (Join-Path $root 'skill\step-recorder\bin'))
if ($Install) { $targets += Join-Path $HOME '.claude\skills\step-recorder\bin' }
foreach ($t in $targets) {
    New-Item -ItemType Directory -Force $t | Out-Null
    try {
        Copy-Item $exe $t -Force   # single file: everything else is inside it
        "updated $t\steprec.exe ($([math]::Round((Get-Item $exe).Length / 1MB, 1)) MB$(if ($SelfContained) { ', self-contained' }))"
    }
    catch { Write-Warning "$t\steprec.exe is in use (close the Step Recorder app or recording that runs it): $($_.Exception.Message)" }
}
if ($WithModel) {
    # Pinned like BuiltInWhisper.cs, which also checks the size when it loads the file.
    $sha = '60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe'
    $model = Join-Path $root 'app\models\ggml-base.bin'
    New-Item -ItemType Directory -Force (Split-Path $model) | Out-Null
    if (-not (Test-Path $model) -or (Get-FileHash $model).Hash -ne $sha) {
        $have = Join-Path $env:LOCALAPPDATA 'StepRecorder\models\ggml-base.bin'
        if (Test-Path $have) { Copy-Item $have $model -Force }
        else { Invoke-WebRequest 'https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-base.bin' -OutFile $model -UseBasicParsing }
        if ((Get-FileHash $model).Hash -ne $sha) { Remove-Item $model; throw 'the speech model is damaged (checksum mismatch)' }
    }
    "speech model in $model"
}
if ($Install) {
    Copy-Item (Join-Path $root 'skill\step-recorder\SKILL.md') (Join-Path $HOME '.claude\skills\step-recorder\SKILL.md') -Force
    "installed the skill to $HOME\.claude\skills\step-recorder"
}

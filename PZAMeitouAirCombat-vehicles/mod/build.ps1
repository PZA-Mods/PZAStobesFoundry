# PZA's Air Combat for Meitou: build the code mod and stage its install folder. Author: PZA. Licence: GPLv3 or later.
#
#   .uild.ps1            build Release, stage out\PZAStobesFoundry\ (PZAAirCombat.Meitou.dll, meitou.json, PZAStobesFoundry.mod)
#   .uild.ps1 -Fuzz      also run the fuzz harness (testsuzz, PZA's Meitou UI fuzz kit); -Check runs it too
#   .uild.ps1 -Check     the fuzz harness (no offline game check yet in 0.1.0: the headless run is the game check)
#   -MeitouDir <dir>       the unpacked Meitou release the mod is built against (default: MeitouDir in mod\local.props, git-ignored; 0.20.1)
#
# It installs nothing. out\ is git-ignored.
param(
    [switch]$Check,
    [switch]$Fuzz,
    [string]$MeitouDir = "",
    [string]$NetMeitouDir = "",
    [string]$RunOn = "",
    # a folder with stand-in sounds for the user's own game only (no licence to pass them on): staged with a marker file that the release guard refuses.
    # Never set by a release: without it the Gutterhog has its normal cannon.
    [string]$PrivateSounds = ""
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$localProps = Join-Path $here "local.props"
if ($MeitouDir -eq "" -and (Test-Path $localProps)) { $MeitouDir = ([xml](Get-Content $localProps -Raw)).Project.PropertyGroup.MeitouDir }
if (-not $MeitouDir) { throw "Set -MeitouDir <unpacked Meitou release> or create mod\local.props (see the comment in the csproj)" }
$MeitouDir = [System.IO.Path]::GetFullPath($MeitouDir)
if (-not (Test-Path (Join-Path $MeitouDir "MeitouClient.dll"))) { throw "MeitouClient.dll not found in $MeitouDir" }

& dotnet build (Join-Path $here "PZAAirCombat.Meitou.csproj") -c Release -nologo "-p:MeitouDir=$MeitouDir"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }

$bin = Get-ChildItem (Join-Path $here "bin\Release") -Directory | Sort-Object LastWriteTime -Descending | Select-Object -First 1
$stage = Join-Path $here "out\PZAStobesFoundry"   # 0.11.1: the mod is "Stobe's Foundry by PZA", folder and load-order name PZAStobesFoundry (user 2026-12-11)
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }   # our own build output (git-ignored), remade each build
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item (Join-Path $bin.FullName "PZAAirCombat.Meitou.dll") $stage -Force
# 0.17.12 multiplayer: PZAAirCombat.Net.dll (mod\net), built against a Meitou with the networked mod API (0.27.1 nightlies; NetMeitouDir in
# mod\local.props or -NetMeitouDir); at the folder root so multiplayer parity hashes it, never in meitou.json's assemblies
if ($NetMeitouDir -eq "" -and (Test-Path $localProps)) { $NetMeitouDir = [string]([xml](Get-Content $localProps -Raw)).Project.PropertyGroup.NetMeitouDir }
if ($NetMeitouDir -eq "") { throw "PZAAirCombat.Net.dll needs a Meitou with the networked mod API (0.27.1 nightlies): pass -NetMeitouDir or set NetMeitouDir in mod\local.props" }
$NetMeitouDir = [System.IO.Path]::GetFullPath($NetMeitouDir)
if (-not (Test-Path (Join-Path $NetMeitouDir "MeitouClient.dll"))) { throw "PZAAirCombat.Net.dll needs a Meitou with the networked mod API: pass -NetMeitouDir or set NetMeitouDir in mod\local.props" }
& dotnet build (Join-Path $here "net\PZAAirCombat.Net.csproj") -c Release -nologo "-p:MeitouDir=$NetMeitouDir" "-p:ModDll=$(Join-Path $stage 'PZAAirCombat.Meitou.dll')"
if ($LASTEXITCODE -ne 0) { throw "dotnet build of the net shim failed ($LASTEXITCODE)" }
Copy-Item (Join-Path $here "net\bin\Release\net11.0\PZAAirCombat.Net.dll") $stage -Force
# Meitou refuses a meitou.json that starts with a UTF-8 byte-order mark ("'0xEF' is an invalid start of a value": the whole code mod off).
# Windows PowerShell's Set-Content -Encoding utf8 writes one; 0.13.0-0.13.4 shipped with it and never loaded (user's log, 2026-12-12)
$manifest = [System.IO.File]::ReadAllBytes((Join-Path $here "meitou.json"))
if ($manifest.Length -ge 3 -and $manifest[0] -eq 0xEF -and $manifest[1] -eq 0xBB -and $manifest[2] -eq 0xBF) {
    throw "mod\meitou.json starts with a UTF-8 byte-order mark: Meitou will not load the mod. Save it as UTF-8 without BOM."
}
Copy-Item (Join-Path $here "meitou.json") $stage -Force
New-Item -ItemType Directory -Force (Join-Path $stage "sounds") | Out-Null
Copy-Item (Join-Path $here "sounds\*.wav") (Join-Path $stage "sounds") -Force
Copy-Item (Join-Path $here "sounds\CREDITS.txt") (Join-Path $stage "sounds") -Force
# in the mod only, never in the public source (their licence; sounds-mod-only\README.txt); a source tree without them builds too: the normal cannon plays
if (Test-Path (Join-Path $here "sounds-mod-only")) { Copy-Item (Join-Path $here "sounds-mod-only\*.wav") (Join-Path $stage "sounds") -Force }
if ($PrivateSounds) {
    if ($Check) { throw "-PrivateSounds is for the user's own game only, never for a release check" }
    Copy-Item (Join-Path $PrivateSounds "plane_*.wav") (Join-Path $stage "sounds") -Force
    Set-Content (Join-Path $stage "sounds\PRIVATE-DO-NOT-SHIP.txt") "Holds recordings without a known licence, for the user's own game only. Not for the Workshop, GitHub or anybody else." -Encoding ascii
}
# 0.17.37: the vest run's cue sheet (Shift + -); behemoth_cue.txt is the player's own file and is not shipped (an install would overwrite it)
Copy-Item (Join-Path $here "vest_cue.txt") $stage -Force
New-Item -ItemType Directory -Force (Join-Path $stage "models") | Out-Null
Copy-Item (Join-Path $here "models\*") (Join-Path $stage "models") -Force
New-Item -ItemType Directory -Force (Join-Path $stage "flipbooks") | Out-Null
Copy-Item (Join-Path $here "flipbooks\*") (Join-Path $stage "flipbooks") -Force
New-Item -ItemType Directory -Force (Join-Path $stage "icons") | Out-Null   # 0.28.3: the vehicle components' item icons (tools\art\render_icons.py)
Copy-Item (Join-Path $here "icons\*.png") (Join-Path $stage "icons") -Force
New-Item -ItemType Directory -Force (Join-Path $stage "ui") | Out-Null   # 0.30.0: the panel's terminal look (tools\art\build_foundry_ui.py)
Copy-Item (Join-Path $here "ui\*") (Join-Path $stage "ui") -Force
if (Test-Path (Join-Path $here "lang")) {
    New-Item -ItemType Directory -Force (Join-Path $stage "lang") | Out-Null
    Copy-Item (Join-Path $here "lang\meitou.*.txt") (Join-Path $stage "lang") -Force -ErrorAction SilentlyContinue
}

# the data mod Meitou lists the folder by, with the Scrap PDW + Scrap Rounds records (since 0.13.0). Built by PZA's own FCS
# record tool (OpenConstructionSet) and committed here, as PZA's other Meitou mods do
$dataMod = Join-Path $here "PZAStobesFoundry.mod"
if (-not (Test-Path $dataMod)) { throw "mod\PZAStobesFoundry.mod is missing: it is committed with the source; check out the whole repo" }
Copy-Item $dataMod (Join-Path $stage "PZAStobesFoundry.mod") -Force

# 2026-12-07: 0.5.3 and 0.6.0 were staged from a worktree that never had the generated catapult, rocket and aim-ring meshes: they shipped
# invisible. Every mesh the code names must be in the stage, with the material file, or the build fails.
$named = Get-ChildItem (Join-Path $here "src") -Recurse -Filter *.cs | Select-String -Pattern 'pza_[a-z0-9_]+\.mesh' -AllMatches | ForEach-Object { $_.Matches.Value } | Sort-Object -Unique
$missing = @($named | Where-Object { -not (Test-Path (Join-Path $stage "models\$_")) })
$textures = @(Select-String -Path (Join-Path $here "models\*.material") -Pattern '^\s*texture\s+(\S+\.dds)' | ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object -Unique)
$missing += @($textures | Where-Object { -not (Test-Path (Join-Path $stage "models\$_")) })
if ($missing.Count -gt 0) { throw "missing from the stage: $($missing -join ', ') (generate them with tools\art\build_*.py)" }
# 0.26.0: the rust-tan skin draws pza_canonbody_X for every pza_behemoth_X (StobeLook.Skin): each needs its twin
$twins = @(Get-ChildItem (Join-Path $stage "models") -Filter "pza_behemoth_*.mesh" | Where-Object { -not (Test-Path (Join-Path $stage ("models\" + $_.Name.Replace("pza_behemoth_", "pza_canonbody_")))) })
if ($twins.Count -gt 0) { throw "no rust-tan twin for: $($twins.Name -join ', ') (tools\art\parts_out.py --mod)" }
$handCheck = Join-Path $here "..\tools\art\check_behemoth_hands.py"
if (Test-Path $handCheck) {
    & python -I $handCheck (Join-Path $stage "models")
    if ($LASTEXITCODE -ne 0) { throw "behemoth hand orientation check failed ($LASTEXITCODE)" }
}
Write-Host "models: $($named.Count) meshes and $($textures.Count) textures named, all staged"
Write-Host "staged $stage :"
Get-ChildItem $stage -Recurse -File | ForEach-Object { Write-Host ("  {0,-28} {1,8} bytes" -f $_.FullName.Substring($stage.Length + 1), $_.Length) }

# the fuzz harness (tests\fuzz, PZA's Meitou UI fuzz kit): -Fuzz runs it, and so does every -Check (a release also needs the mutation check,
# PZAMeitouUi\fuzz\mutate.py). It never starts the game.
if ($Fuzz -or $Check) {
    $fuzzRunner = Join-Path $here "..\..\PZAMeitouUi\fuzz\run_fuzz.ps1"
    & powershell -NoProfile -ExecutionPolicy Bypass -File $fuzzRunner -Repo (Join-Path $here "..") -MeitouDir $MeitouDir
    if ($LASTEXITCODE -ne 0) { throw "fuzz FAILED ($LASTEXITCODE): report in tests\out\fuzz\fuzz-report.txt" }
}

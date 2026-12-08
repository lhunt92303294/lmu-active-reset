# LMU Active Reset - builds Sector's reset module (MIT, by illandiii) for another LMU build and writes the
# matching build pack into third_party\sector-runtime\builds\<id>\ (or -OutDir). The release workflow runs this before
# it builds the app.
#
#   powershell -ExecutionPolicy Bypass -File third_party\sector-native\Build-SectorPack.ps1 -ZigPath C:\zig\zig.exe [-Layout <id>]
#
# Needs Zig 0.16.0 (https://ziglang.org/download/, the x86_64-windows zip, unpacked anywhere). The LMU build itself is
# not needed on this PC: everything about it is in its layout file (-LayoutDir, default layouts\). Without -Layout the
# script builds a pack for every verified layout file there, plus Sector's own build ("sector") unless -NoOwn.
# -AppVersion writes the app version into build.json: the app only uses such a pack (an imported one) with that version.
# The LMU folder is only ever read.
param(
    [Parameter(Mandatory = $true)][string]$ZigPath,
    [string]$LmuFolder = 'C:\Program Files (x86)\Steam\steamapps\common\Le Mans Ultimate',
    [string]$Layout = '',
    [string]$LayoutDir = '',
    [string]$OutDir = '',
    [string]$AppVersion = '',
    [switch]$NoOwn
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$root = Split-Path -Parent (Split-Path -Parent $here)          # the LMU Active Reset folder
$runtime = Join-Path $root 'third_party\sector-runtime'
$python = Join-Path $runtime 'python\python.exe'                # Sector's embedded Python runs layout_tool.py
function Fail([string]$message) { Write-Host ''; Write-Host "FAILED: $message" -ForegroundColor Red; exit 1 }
function Sha256([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function WriteJson([string]$path, $value) {
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null
    [IO.File]::WriteAllText($path, ($value | ConvertTo-Json -Depth 8) + "`n", (New-Object Text.UTF8Encoding $false))
}

if (-not (Test-Path -LiteralPath $ZigPath)) { Fail "zig.exe not found: $ZigPath" }
if (-not (Test-Path -LiteralPath $python)) { Fail "Sector's Python not found: $python" }
$exe = Join-Path $LmuFolder 'Le Mans Ultimate.exe'
if (-not $LayoutDir) { $LayoutDir = Join-Path $here 'layouts' }
if (-not $OutDir) { $OutDir = Join-Path $runtime 'builds' }
$layouts = @(if (Test-Path -LiteralPath $LayoutDir) { Get-ChildItem -LiteralPath $LayoutDir -Filter '*.json' | Sort-Object Name })
if (-not $Layout) {
    # No layout named: build a pack for every verified layout file, one after the other.
    $ready = @($layouts | Where-Object { (Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json).verified -ne $false })
    # Active Reset: also Sector's own build, compiled from this source (opt-in pack "sector-ar": the exact restore
    # after the pits needs this module; Sector's original module stays the default)
    if (-not $NoOwn) { $ready = @($ready) + @([pscustomobject]@{ BaseName = 'sector' }) }
    if ($ready.Count -eq 0) { Fail "no verified layout in $LayoutDir" }
    foreach ($item in $ready) {
        Write-Host ''; Write-Host "=== $($item.BaseName) ===" -ForegroundColor Cyan
        # (an empty value can't be passed through -File: only the options that are set)
        $pass = @('-ZigPath', $ZigPath, '-LmuFolder', $LmuFolder, '-Layout', $item.BaseName, '-LayoutDir', $LayoutDir, '-OutDir', $OutDir)
        if ($AppVersion) { $pass += @('-AppVersion', $AppVersion) }
        & powershell -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath @pass
        if ($LASTEXITCODE -ne 0) { Fail "the pack for $($item.BaseName) was not built" }
    }
    Write-Host ''; Write-Host "All build packs ready: $($ready.BaseName -join ', ')" -ForegroundColor Green
    exit 0
}
$own = $Layout -eq 'sector'
if ($own) {
    # Sector's own build: the source's default layout (lmu_build_layout.h), identity values from Sector's runtime files
    $layoutFile = 'sector'
    $baseTelemetry = Get-Content -LiteralPath (Join-Path $runtime 'compatibility\steam-25661166-telemetry.json') -Raw | ConvertFrom-Json
    $spec = [pscustomobject]@{
        id = 'sector-ar'; name = "Sector's build, Active Reset module"; verified = $true
        exe_sha256 = '66942337813b301b87d12edfa330f33354a2a4b8cd9b048885cbf77eb6f940cf'; app_build = 14200
        files = @($baseTelemetry.files); ui_contract = $baseTelemetry.ui_contract
        targets = @((Get-Content -LiteralPath (Join-Path $runtime 'compatibility\steam-25661166-physical-reset-v28.json') -Raw | ConvertFrom-Json).targets)
    }
} else {
    $layoutFile = Join-Path $LayoutDir "$Layout.json"
    if (-not (Test-Path -LiteralPath $layoutFile)) { Fail "unknown layout: $Layout (known: $($layouts.BaseName -join ', '), sector)" }
    & $python (Join-Path $here 'layout_tool.py') check $layoutFile
    if ($LASTEXITCODE -ne 0) { Fail "the layout file has an error (see above)" }
    $spec = Get-Content -LiteralPath $layoutFile -Raw | ConvertFrom-Json
    if ($spec.verified -eq $false) { Fail "layout $Layout is a draft (`"verified`": false): its values have not been checked for this LMU build yet" }
}
$zigVersion = (& $ZigPath version) 2>$null
Write-Host "Zig $zigVersion - layout $($spec.id) ($($spec.name))"
if ($zigVersion -notlike '0.16*') { Write-Host "Note: Sector is built with Zig 0.16.0; this is $zigVersion." -ForegroundColor Yellow }

# 1. The identity values come from the layout file (taken from a Copy log of a PC with that LMU build), so the
#    pack can be built on a PC without that build. If this PC has it installed, they are measured and compared.
$measure = $false
if (Test-Path -LiteralPath $exe) {
    $exeHash = Sha256 $exe
    if ($exeHash -eq $spec.exe_sha256) { $measure = $true; Write-Host 'This PC has that LMU build: measuring its files.' }
    else { Write-Host "The LMU on this PC is another build (exe $($exeHash.Substring(0,8))) - using the values stored in the layout." }
} else { Write-Host 'No LMU found on this PC - using the values stored in the layout.' }

# 2. Compile the module (same sources and options as Sector's Build-PhysicalResetHost.ps1, plus the layout define).
$src = Join-Path $here 'src\native'
function Source([string]$name) {
    $found = @(Get-ChildItem -LiteralPath $src -Recurse -File -Filter $name)
    if ($found.Count -ne 1) { Fail "source $name found $($found.Count) times" }
    return $found[0].FullName
}
$core = @(
    'rigid_restore_core', 'bar_constraint_core', 'ball_constraint_core',
    'angular_constraint_core', 'constraint_group_core', 'fuel_restore_core',
    'wheel_inertia_core', 'tire_inertia_core', 'mechanical_prepare_core',
    'checkpoint_bank', 'tire_persistent_core', 'checkpoint_persistent_bank',
    'checkpoint_vehicle_partial', 'checkpoint_transmission_partial',
    'checkpoint_cached_mass', 'checkpoint_solver_history', 'checkpoint_engine_integration',
    'restore_transaction', 'vehicle_restore_plan', 'checkpoint_native_cache',
    'vehicle_memory_bindings', 'checkpoint_tire_thermal', 'checkpoint_tread_history',
    'wheel_restore_core', 'checkpoint_wheel_phase', 'restore_thermal_plan',
    'checkpoint_brake_state', 'checkpoint_driveline_cache', 'checkpoint_driveline_outputs',
    'checkpoint_powertrain_control', 'checkpoint_shift_transient', 'checkpoint_energy_store', 'checkpoint_pit_limiter', 'physical_scoring_transaction',
    'restore_flow', 'lap_scoring_plan', 'native_memory_backend',
    'active_reset_control', 'active_reset_native'
) | ForEach-Object { Source "$_.c" }
$native = @(
    'vehicle_checkpoint', 'vehicle_state_reader',
    'vehicle_restore_adapter', 'contact_rebuild',
    'bodywork_checkpoint', 'graphics_lifetime',
    'native_lock_witness', 'native_lifetime_pin', 'native_lifetime_handoff',
    'fenced_restore', 'simulation_fence', 'active_reset_boundary',
    'native_lifecycle_epoch', 'vehicle_lifecycle_hooks',
    'game_compatibility', 'physical_reset_host', 'graphics_lifetime_hooks'
) | ForEach-Object { Source "$_.cpp" }
$minhook = Join-Path $here 'third_party\minhook'
$hook = @('src\buffer.c', 'src\hook.c', 'src\trampoline.c', 'src\hde\hde64.c') | ForEach-Object { Join-Path $minhook $_ }
$work = Join-Path $here 'work'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$env:ZIG_GLOBAL_CACHE_DIR = Join-Path $work 'zig-cache'
$env:ZIG_LOCAL_CACHE_DIR = Join-Path $work 'zig-local-cache'
$dll = Join-Path $work "lmu-physical-reset-v28-$($spec.id).dll"
$generated = Join-Path $work 'generated'
New-Item -ItemType Directory -Force -Path $generated | Out-Null
$options = @('-O2', '-Wall', '-Wextra', '-Werror', '-Wno-deprecated', '-target', 'x86_64-windows-gnu', '-DLMU_RESET_HOST_REVISION=28')
if (-not $own) {
    & $python (Join-Path $here 'layout_tool.py') header $layoutFile (Join-Path $generated 'lmu_layout_generated.h')
    if ($LASTEXITCODE -ne 0) { Fail 'the layout header could not be written' }
    $options += @('-DLMU_LAYOUT_GENERATED', '-I', $generated)
}
Write-Host 'Compiling the reset module...'
& $ZigPath c++ @options -shared -I (Join-Path $minhook 'include') @core @native @hook -ladvapi32 -o $dll
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dll)) { Fail 'the module did not compile (see the messages above)' }
$dllHash = Sha256 $dll
Write-Host "Module: $dll ($dllHash)"

# 3. What Sector's runtime checks for this build: 5 files, the UI bundle that holds the offline check, appBuild.
$files = @($spec.files | ForEach-Object { [ordered]@{ relative_path = $_.relative_path; size = [long]$_.size; sha256 = $_.sha256 } })
$ui = @([ordered]@{ member = $spec.ui_contract.member; size = [long]$spec.ui_contract.size; sha256 = $spec.ui_contract.sha256 })
if ($measure) {
    $measured = @()
    foreach ($rel in @('Le Mans Ultimate.exe', 'PluginsAdapter.exe', 'Support\SharedMemoryInterface\SharedMemoryInterface.hpp',
            'Support\SharedMemoryInterface\InternalsPlugin.hpp', 'Support\SharedMemoryInterface\PluginObjects.hpp')) {
        $path = Join-Path $LmuFolder $rel
        if (-not (Test-Path -LiteralPath $path)) { Fail "$rel not found in the LMU folder" }
        $measured += [ordered]@{ relative_path = $rel; size = (Get-Item -LiteralPath $path).Length; sha256 = (Sha256 $path).ToUpperInvariant() }
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $LmuFolder 'Bin\UI.zip'))
    $found = @()
    try {
        foreach ($entry in $zip.Entries) {
            if (-not $entry.FullName.EndsWith('.js') -or $entry.Length -lt 65536) { continue }
            $stream = $entry.Open(); $memory = New-Object IO.MemoryStream; $stream.CopyTo($memory); $stream.Dispose()
            $bytes = $memory.ToArray()
            $text = [Text.Encoding]::UTF8.GetString($bytes)
            if ($text.Contains('getIsSingleplayer') -and $text.Contains('SETTING_GRANDPRIX')) {
                $sha = [Security.Cryptography.SHA256]::Create()
                $hash = ([BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', '').ToLowerInvariant()
                $found += [ordered]@{ member = $entry.FullName.Replace('\', '/'); size = $bytes.Length; sha256 = $hash }
            }
        }
    } finally { $zip.Dispose() }
    if ($found.Count -ne 1) { Fail "expected one UI bundle with the offline check (getIsSingleplayer + SETTING_GRANDPRIX), found $($found.Count)" }
    for ($i = 0; $i -lt 5; $i++) {
        if ($measured[$i].sha256 -ne $files[$i].sha256) { Write-Host "Note: $($measured[$i].relative_path) differs from the layout - using this PC's file." -ForegroundColor Yellow }
    }
    if ($found[0].sha256 -ne $ui[0].sha256) { Write-Host 'Note: the UI bundle differs from the layout - using this PC''s bundle.' -ForegroundColor Yellow }
    $files = $measured; $ui = $found
}
Write-Host "UI contract: $($ui[0].member)"

# 4. The build pack (same file names as Sector's own build, so its Python checks stay unchanged).
$pack = Join-Path $OutDir $spec.id
if (Test-Path -LiteralPath $pack) { Remove-Item -LiteralPath $pack -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $pack 'files\bin') | Out-Null
Copy-Item -LiteralPath $dll -Destination (Join-Path $pack 'files\bin\lmu-physical-reset-v28-25661166.dll')
$base = Get-Content -LiteralPath (Join-Path $runtime 'compatibility\steam-25661166-physical-reset-v28.json') -Raw | ConvertFrom-Json
WriteJson (Join-Path $pack 'files\compatibility\steam-25661166-physical-reset-v28.json') ([ordered]@{
        build = [int]$spec.app_build; dll_sha256 = $dllHash; targets = @($spec.targets)
        experimental = $base.experimental; maximum_speed_ms = $base.maximum_speed_ms
        maximum_displacement_m = $base.maximum_displacement_m; writes_require_command = $base.writes_require_command })
$telemetry = Get-Content -LiteralPath (Join-Path $runtime 'compatibility\steam-25661166-telemetry.json') -Raw | ConvertFrom-Json
$contract = $telemetry.ui_contract
$contract.member = $ui[0].member; $contract.size = $ui[0].size; $contract.sha256 = $ui[0].sha256
$contract.source = "Active Reset build pack $($spec.id): the bundle with getIsSingleplayer and SETTING_GRANDPRIX"
WriteJson (Join-Path $pack 'files\compatibility\steam-25661166-telemetry.json') ([ordered]@{
        recorded_utc = (Get-Date).ToUniversalTime().ToString('o'); steam_appid = $telemetry.steam_appid; steam_buildid = $null
        files = $files; observation_build = [int]$spec.app_build; physics_compatible = $telemetry.physics_compatible
        diagnostic_sha256 = $telemetry.diagnostic_sha256; ui_contract = $contract
        reset_permitted = $telemetry.reset_permitted; continuous_capture = $telemetry.continuous_capture })
$bodywork = $true
if (-not $own) { $bodywork = -not [bool]$spec.layout.no_bodywork }
$buildInfo = [ordered]@{
        name = $spec.name; exe_sha256 = $spec.exe_sha256; app_build = [int]$spec.app_build; ready = $true
        opt_in = $own; revision = 28; dll_sha256 = $dllHash; zig = "$zigVersion"; built_utc = (Get-Date).ToUniversalTime().ToString('o')
        # v0.16.0: can the module undo bodywork damage and lost wheels? (no on a build without the bodywork port)
        bodywork = $bodywork }
if ($AppVersion) { $buildInfo.app_version = $AppVersion }   # an imported pack: only for this app version
WriteJson (Join-Path $pack 'build.json') $buildInfo
# Car-state starting places for the position restore on this build (proven on Sector's build, moved with this layout)
& $python (Join-Path $here 'layout_tool.py') seeds $layoutFile (Join-Path $here 'car-seeds\proven-25661166.json') (Join-Path $pack 'car-seeds.json')
if ($LASTEXITCODE -ne 0) { Fail 'the car-state seeds could not be written' }
Write-Host ''
Write-Host "Build pack ready: $pack" -ForegroundColor Green
Write-Host 'Module:'
Write-Host "  $dll"

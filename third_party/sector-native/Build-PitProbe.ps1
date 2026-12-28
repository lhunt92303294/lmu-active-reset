# LMU Active Reset (pit test) - builds Sector's read-only snapshot observer (v28, LMU Steam build 25661166 = exe 66942337,
# MIT, by illandiii) from source, and the table of where each part of its frame sits. The release workflow runs this.
# Output: third_party\sector-runtime\bin\lmu-snapshot-observer-25661166-v28.dll and
#         third_party\sector-runtime\compatibility\pit-probe-v28.json (frame offsets + the module's SHA-256).
#
#   powershell -ExecutionPolicy Bypass -File third_party\sector-native\Build-PitProbe.ps1 -ZigPath C:\zig\zig.exe
param([Parameter(Mandatory = $true)][string]$ZigPath)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$root = Split-Path -Parent (Split-Path -Parent $here)
$runtime = Join-Path $root 'third_party\sector-runtime'
function Fail([string]$message) { Write-Host ''; Write-Host "FAILED: $message" -ForegroundColor Red; exit 1 }
if (-not (Test-Path -LiteralPath $ZigPath)) { Fail "zig.exe not found: $ZigPath" }

$src = Join-Path $here 'src\native'
function Source([string]$name) {
    $found = @(Get-ChildItem -LiteralPath $src -Recurse -File -Filter $name)
    if ($found.Count -ne 1) { Fail "source $name found $($found.Count) times" }
    return $found[0].FullName
}
# the C parts the observer uses (the same files as the reset module, without its host)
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
    'checkpoint_powertrain_control', 'checkpoint_shift_transient', 'checkpoint_energy_store', 'checkpoint_pit_limiter'
) | ForEach-Object { Source "$_.c" }
$observer = Source 'snapshot_observer_v28_25661166.cpp'
$minhook = Join-Path $here 'third_party\minhook'
$hook = @('src\buffer.c', 'src\hook.c', 'src\trampoline.c', 'src\hde\hde64.c') | ForEach-Object { Join-Path $minhook $_ }
$work = Join-Path $here 'work-pit-probe'
New-Item -ItemType Directory -Force -Path $work | Out-Null
# Zig's own libraries: shared with Build-SectorPack.ps1, so they are compiled once
$env:ZIG_GLOBAL_CACHE_DIR = Join-Path $here 'work\zig-cache'
$env:ZIG_LOCAL_CACHE_DIR = Join-Path $work 'zig-local-cache'
$options = @('-O2', '-Wall', '-Wextra', '-Wno-deprecated', '-target', 'x86_64-windows-gnu')

Write-Host 'Compiling the snapshot observer...'
$dll = Join-Path $work 'lmu-snapshot-observer-25661166-v28.dll'
& $ZigPath c++ @options -shared -I (Join-Path $minhook 'include') $observer @core @hook -ladvapi32 -o $dll
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dll)) { Fail 'the observer did not compile (see the messages above)' }

Write-Host 'Measuring the frame...'
$tool = Join-Path $work 'pit-probe-offsets.exe'
& $ZigPath c++ @options -I (Join-Path $minhook 'include') (Join-Path $here 'pit-probe\pit_probe_offsets.cpp') -o $tool
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $tool)) { Fail 'the offsets tool did not compile' }
$json = (& $tool) -join "`n"
if ($LASTEXITCODE -ne 0) { Fail 'the offsets tool failed' }
$table = $json | ConvertFrom-Json
if ($table.frame_size -ne 344952) { Fail "unexpected frame size $($table.frame_size)" }
$hash = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash.ToLowerInvariant()
$table | Add-Member -NotePropertyName dll_sha256 -NotePropertyValue $hash
$table | Add-Member -NotePropertyName exe_sha256 -NotePropertyValue '66942337813b301b87d12edfa330f33354a2a4b8cd9b048885cbf77eb6f940cf'

Copy-Item -LiteralPath $dll -Destination (Join-Path $runtime 'bin\lmu-snapshot-observer-25661166-v28.dll') -Force
[IO.File]::WriteAllText((Join-Path $runtime 'compatibility\pit-probe-v28.json'), ($table | ConvertTo-Json -Depth 6) + "`n", (New-Object Text.UTF8Encoding $false))
Write-Host "Pit test observer ready ($hash)" -ForegroundColor Green

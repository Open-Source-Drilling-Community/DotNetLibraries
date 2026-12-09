param(
    [Parameter(Mandatory = $true)]
    [string] $SourceZip,
    [Parameter(Mandatory = $true)]
    [string] $OutputCsv,
    [string] $CaseXml,
    [int] $MaximumElapsedSeconds = 140000,
    [double] $InitialAccessibleBottomHoleDepth = 1350.0,
    [string[]] $ForbiddenIdentityToken = @()
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$culture = [Globalization.CultureInfo]::InvariantCulture
$styles = [Globalization.DateTimeStyles]::AllowWhiteSpaces
$missing = -999.25

if ([string]::IsNullOrWhiteSpace($CaseXml)) {
    $CaseXml = Join-Path (Split-Path -Parent $OutputCsv) 'AnonymizedPlaybackCase.xml'
}
if (-not [IO.File]::Exists($CaseXml)) {
    throw "The compact case XML is required to locate the downhole ECD sensor and pressure datum: $CaseXml"
}
[xml]$caseDocument = [IO.File]::ReadAllText($CaseXml)
$ecdDefinition = $caseDocument.SimplifiedTransientCase.DownholeEcdMeasurement
if ($null -eq $ecdDefinition) { throw 'The compact case XML has no DownholeEcdMeasurement definition.' }
$ecdSensorOffset = [double]::Parse($ecdDefinition.representativeDistanceAboveBit, $culture)
$ecdSensorOffsetMinimum = [double]::Parse($ecdDefinition.minimumDistanceAboveBit, $culture)
$ecdSensorOffsetMaximum = [double]::Parse($ecdDefinition.maximumDistanceAboveBit, $culture)
$ecdSurfacePressure = [double]::Parse($ecdDefinition.surfaceAbsolutePressure, $culture)
$ecdGravity = [double]::Parse($ecdDefinition.gravity, $culture)
if ($ecdDefinition.equivalentDensityUnit -ne 'kg/m3' -or
    $ecdDefinition.measurementDepthReference -ne 'MD' -or
    $ecdDefinition.verticalDepthReference -ne 'TVDRTE' -or
    $ecdDefinition.pressureReference -ne 'absolute' -or
    $ecdDefinition.surfacePressureReference -ne 'atmospheric' -or
    $ecdSensorOffsetMinimum -lt 0.0 -or
    $ecdSensorOffset -lt $ecdSensorOffsetMinimum -or
    $ecdSensorOffset -gt $ecdSensorOffsetMaximum -or
    $ecdSurfacePressure -le 0.0 -or $ecdGravity -le 0.0) {
    throw 'The DownholeEcdMeasurement definition has inconsistent units, references, or sensor offsets.'
}
$ecdVerticalDepthPoints = @($ecdDefinition.VerticalDepthProfile.Point | ForEach-Object {
    [pscustomobject]@{
        Md = [double]::Parse($_.md, $culture)
        Tvd = [double]::Parse($_.tvdRte, $culture)
    }
} | Sort-Object Md)
if ($ecdVerticalDepthPoints.Count -lt 2) {
    throw 'The DownholeEcdMeasurement vertical-depth profile requires at least two points.'
}
for ($pointIndex = 1; $pointIndex -lt $ecdVerticalDepthPoints.Count; $pointIndex++) {
    if ($ecdVerticalDepthPoints[$pointIndex].Md -le $ecdVerticalDepthPoints[$pointIndex - 1].Md -or
        $ecdVerticalDepthPoints[$pointIndex].Tvd -lt $ecdVerticalDepthPoints[$pointIndex - 1].Tvd) {
        throw 'The DownholeEcdMeasurement vertical-depth profile must increase monotonically in MD and TVDRTE.'
    }
}

function Interpolate-EcdTvd([double] $measuredDepth) {
    if ($measuredDepth -lt $ecdVerticalDepthPoints[0].Md -or
        $measuredDepth -gt $ecdVerticalDepthPoints[-1].Md) { return $null }
    for ($pointIndex = 1; $pointIndex -lt $ecdVerticalDepthPoints.Count; $pointIndex++) {
        $upper = $ecdVerticalDepthPoints[$pointIndex]
        if ($measuredDepth -le $upper.Md) {
            $lower = $ecdVerticalDepthPoints[$pointIndex - 1]
            $fraction = ($measuredDepth - $lower.Md) / ($upper.Md - $lower.Md)
            return $lower.Tvd + $fraction * ($upper.Tvd - $lower.Tvd)
        }
    }
    return $null
}
$names = @(
    'BLOCKPOS', 'ROP', 'HKLD', 'WOB', 'TORQ', 'DEPTH_HOLE', 'DEPTH_BIT',
    'RPM_SURF', 'PUMP_PRESS', 'MUD_FLOW_IN', 'NB_AZI', 'NB_INCLINATION',
    'DH_PRESS_ECD', 'TEMP_DH', 'DEPTH_RETURNS', 'PIT_ACT_CHA', 'PIT_TRIP_02',
    'PIT_TRIP_01'
)
$limits = @{
    BLOCKPOS = @(-5.0, 60.0); ROP = @(-50.0, 500.0); HKLD = @(0.0, 500.0)
    WOB = @(-50.0, 150.0); TORQ = @(-150000.0, 150000.0)
    DEPTH_HOLE = @(0.0, 3000.0); DEPTH_BIT = @(0.0, 3000.0)
    RPM_SURF = @(-300.0, 300.0); PUMP_PRESS = @(-5.0, 1000.0)
    MUD_FLOW_IN = @(-100.0, 5000.0); NB_AZI = @(-360.0, 720.0)
    NB_INCLINATION = @(-5.0, 180.0); DH_PRESS_ECD = @(500.0, 3000.0)
    TEMP_DH = @(-10.0, 250.0); DEPTH_RETURNS = @(0.0, 4000.0)
    PIT_ACT_CHA = @(-1000000.0, 1000000.0); PIT_TRIP_02 = @(-1000.0, 1000000.0)
    PIT_TRIP_01 = @(-1000.0, 1000000.0)
}
$freshnessSeconds = @{
    BLOCKPOS = 10; ROP = 10; HKLD = 10; WOB = 10; TORQ = 10; DEPTH_HOLE = 60
    DEPTH_BIT = 60; RPM_SURF = 10; PUMP_PRESS = 10; MUD_FLOW_IN = 30
    NB_AZI = 300; NB_INCLINATION = 300; DH_PRESS_ECD = 300; TEMP_DH = 300
    DEPTH_RETURNS = 300; PIT_ACT_CHA = 60; PIT_TRIP_02 = 60; PIT_TRIP_01 = 60
}

function Parse-Number([string] $text, [string] $name) {
    if ([string]::IsNullOrWhiteSpace($text)) { return $null }
    $value = 0.0
    if (-not [double]::TryParse($text, [Globalization.NumberStyles]::Float, $culture, [ref] $value)) { return $null }
    if ([math]::Abs($value - $missing) -lt 0.001) { return $null }
    $range = $limits[$name]
    if ($value -lt $range[0] -or $value -gt $range[1]) { return $null }
    return $value
}

function F([object] $value) {
    if ($null -eq $value) { return '' }
    return ([double]$value).ToString('R', $culture)
}

$zip = [IO.Compression.ZipFile]::OpenRead($SourceZip)
try {
    $entry = $zip.Entries | Where-Object { $_.FullName.EndsWith('.txt', [StringComparison]::OrdinalIgnoreCase) } | Select-Object -First 1
    if ($null -eq $entry) { throw 'The source archive contains no ASCII data file.' }
    $reader = [IO.StreamReader]::new($entry.Open())
    try {
        $header = $reader.ReadLine().Split(',')
        $null = $reader.ReadLine()
        $indices = @{}
        foreach ($name in $names) {
            $index = [Array]::IndexOf($header, $name)
            if ($index -lt 0) { throw "Required source channel $name is absent." }
            $indices[$name] = $index
        }

        $directory = Split-Path -Parent $OutputCsv
        if ($directory) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
        $writer = [IO.StreamWriter]::new($OutputCsv, $false, [Text.UTF8Encoding]::new($false))
        try {
            $writer.WriteLine('elapsed_s,block_elevation_m,top_axial_velocity_m_s,rop_m_s,hook_load_n,wob_n,top_torque_n_m,hole_depth_m,bit_depth_m,top_angular_velocity_rad_s,surface_pressure_pa,inlet_flow_m3_s,azimuth_rad,inclination_rad,downhole_ecd_kg_m3,downhole_ecd_age_s,downhole_ecd_sensor_md_m,downhole_ecd_sensor_tvd_rte_m,downhole_pressure_absolute_pa,downhole_temperature_k,lag_depth_m,active_pit_change_m3,trip_tank_1_m3,trip_tank_2_m3,inlet_temperature_k,inlet_density_kg_m3,rheology_consistency_pa_s_n,rheology_flow_index')
            $state = @{}
            $updated = @{}
            $start = $null
            $next = $null
            $previousBlock = $null
            # DEPTH_HOLE follows the bit during the initial RIH in this source stream. The
            # physical accessible bottom is the documented top of the KOP cement plug, and
            # can only deepen as cement/new formation is actually drilled.
            $effectiveHoleDepth = $InitialAccessibleBottomHoleDepth
            $blockWindow = [Collections.Generic.Queue[double]]::new()
            :sourceLoop while (($line = $reader.ReadLine()) -ne $null) {
                if ([string]::IsNullOrWhiteSpace($line)) { continue }
                $fields = $line.Split(',')
                $timestamp = [DateTimeOffset]::MinValue
                if (-not [DateTimeOffset]::TryParse($fields[0], $culture, $styles, [ref] $timestamp)) { continue }
                if ($null -eq $start) {
                    $start = $timestamp
                    $next = $timestamp
                }
                while ($timestamp -ge $next.AddSeconds(1)) {
                    $elapsed = [int][math]::Round(($next - $start).TotalSeconds)
                    if ($elapsed -gt $MaximumElapsedSeconds) { break sourceLoop }
                    $values = @{}
                    foreach ($name in $names) {
                        if ($state.ContainsKey($name) -and ($next - $updated[$name]).TotalSeconds -le $freshnessSeconds[$name]) {
                            $values[$name] = [double]$state[$name]
                        } else {
                            $values[$name] = $null
                        }
                    }
                    $block = $values.BLOCKPOS
                    $axial = $null
                    if ($null -ne $block) {
                        $blockWindow.Enqueue([double]$block)
                        while ($blockWindow.Count -gt 6) { $null = $blockWindow.Dequeue() }
                        if ($blockWindow.Count -ge 2) {
                            $items = $blockWindow.ToArray()
                            $axialValue = -($items[-1] - $items[0]) / ($items.Length - 1)
                            if ([math]::Abs($axialValue) -le 1.0) { $axial = $axialValue }
                        }
                        $previousBlock = [double]$block
                    }
                    $hook = if ($null -ne $values.HKLD) { [double]$values.HKLD * 9806.65 } else { $null }
                    $wob = if ($null -ne $values.WOB) { [double]$values.WOB * 9806.65 } else { $null }
                    # The source ROP channel follows axial bit movement while tripping. It is a
                    # penetration measurement only with positive on-bottom load; otherwise store
                    # physical ROP as zero, or missing when contact cannot be determined.
                    $rop = if ($null -eq $wob) {
                        $null
                    } elseif ($wob -le 1000.0) {
                        0.0
                    } elseif ($null -ne $values.ROP) {
                        [double]$values.ROP / 3600.0
                    } else {
                        $null
                    }
                    $omega = if ($null -ne $values.RPM_SURF) { [double]$values.RPM_SURF * 2.0 * [math]::PI / 60.0 } else { $null }
                    $spp = if ($null -ne $values.PUMP_PRESS) { [double]$values.PUMP_PRESS * 100000.0 } else { $null }
                    $flow = if ($null -ne $values.MUD_FLOW_IN) { [double]$values.MUD_FLOW_IN / 60000.0 } else { $null }
                    $azimuth = if ($null -ne $values.NB_AZI) { [double]$values.NB_AZI * [math]::PI / 180.0 } else { $null }
                    $inclination = if ($null -ne $values.NB_INCLINATION) { [double]$values.NB_INCLINATION * [math]::PI / 180.0 } else { $null }
                    $temperature = if ($null -ne $values.TEMP_DH) { [double]$values.TEMP_DH + 273.15 } else { $null }
                    $pit = if ($null -ne $values.PIT_ACT_CHA) { [double]$values.PIT_ACT_CHA / 1000.0 } else { $null }
                    $trip1 = if ($null -ne $values.PIT_TRIP_01) { [double]$values.PIT_TRIP_01 / 1000.0 } else { $null }
                    $trip2 = if ($null -ne $values.PIT_TRIP_02) { [double]$values.PIT_TRIP_02 / 1000.0 } else { $null }
                    if ($null -ne $values.DEPTH_HOLE) {
                        $effectiveHoleDepth = [math]::Max($effectiveHoleDepth, [double]$values.DEPTH_HOLE)
                    }
                    $ecdSensorMd = $null
                    $ecdSensorTvd = $null
                    $ecdAbsolutePressure = $null
                    $ecdAge = if ($null -ne $values.DH_PRESS_ECD) {
                        ($next - $updated.DH_PRESS_ECD).TotalSeconds
                    } else { $null }
                    if ($null -ne $values.DH_PRESS_ECD -and $null -ne $values.DEPTH_BIT) {
                        $candidateSensorMd = [double]$values.DEPTH_BIT - $ecdSensorOffset
                        if ($candidateSensorMd -ge 0.0) {
                            $candidateSensorTvd = Interpolate-EcdTvd $candidateSensorMd
                            if ($null -ne $candidateSensorTvd) {
                                $ecdSensorMd = $candidateSensorMd
                                $ecdSensorTvd = [double]$candidateSensorTvd
                                $ecdAbsolutePressure = $ecdSurfacePressure +
                                    [double]$values.DH_PRESS_ECD * $ecdGravity * $ecdSensorTvd
                            }
                        }
                    }
                    $row = @(
                        $elapsed, (F $block), (F $axial), (F $rop), (F $hook), (F $wob), (F $values.TORQ),
                        (F $effectiveHoleDepth), (F $values.DEPTH_BIT), (F $omega), (F $spp), (F $flow),
                        (F $azimuth), (F $inclination), (F $values.DH_PRESS_ECD), (F $ecdAge),
                        (F $ecdSensorMd), (F $ecdSensorTvd), (F $ecdAbsolutePressure), (F $temperature),
                        (F $values.DEPTH_RETURNS), (F $pit), (F $trip1), (F $trip2),
                        '298.15', '1360', '0.105', '0.72'
                    )
                    $writer.WriteLine(($row -join ','))
                    $next = $next.AddSeconds(1)
                }
                foreach ($name in $names) {
                    if ($indices[$name] -ge $fields.Length) { continue }
                    $value = Parse-Number $fields[$indices[$name]] $name
                    if ($null -ne $value) {
                        $state[$name] = $value
                        $updated[$name] = $timestamp
                    }
                }
            }
        } finally {
            if ($null -ne $writer) { $writer.Dispose() }
        }
    } finally {
        $reader.Dispose()
    }
} finally {
    $zip.Dispose()
}

$text = [IO.File]::ReadAllText($OutputCsv)
foreach ($token in $ForbiddenIdentityToken) {
    if (-not [string]::IsNullOrWhiteSpace($token) -and
        $text.Contains($token, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Anonymization check failed: output contains a supplied source identifier."
    }
}

Write-Host "Generated anonymized SI playback: $OutputCsv"

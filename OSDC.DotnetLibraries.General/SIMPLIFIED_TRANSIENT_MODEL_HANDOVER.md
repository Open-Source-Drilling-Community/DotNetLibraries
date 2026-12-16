# Simplified Transient Drilling Model — Conversation Handover

Last updated: 2026-12-02

## Purpose of this file

This is the starting context for a new conversation about the simplified drilling simulator and its calibrated playback application. Read this file before changing code, then inspect the referenced source and READMEs because the implementation remains authoritative.

The work is under:

`C:\OSDC\DotNetLibraries\OSDC.DotnetLibraries.General`

The `AGENTS.md` guidance supplied in the previous conversation explicitly excludes `DotNetLibraries` from its OSDC microservice-specific architecture rules. Its general safe-working, testing, and preservation rules still apply.

## User's high-level objective

Build a fast, reduced-order drilling library/NuGet and an integration dashboard that can:

- simulate coupled drilling mechanics, hydraulics, bit/rock interaction, cuttings transport, and optional heat transfer;
- run substantially faster than real time;
- select reduced, steady-state, transient, or disabled physics according to the use case;
- replay anonymized field signals through a digital twin;
- automatically calibrate identifiable parameters using suitable operating windows;
- persist playback results and calibration state so a run can resume;
- visualize simulated and measured time series without exposing source-well identity.

All library inputs, states, calculations, and persisted engineering values are SI. The UI uses the existing OSDC unit-conversion conventions for presentation.

## Projects and primary documentation

- Library: `OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel`
- Unit tests: `OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest`
- Integration dashboard, playback, and performance cases: `OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest`
- Design: `OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.Design.md`
- Library README: `OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel\readme.md`
- Integration/playback README: `OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest\README.md`

Important: the three simplified-model project directories and the design document currently appear as untracked files in Git. They are the accumulated implementation and must not be deleted or recreated. There are unrelated Streamlines changes in the same working tree; do not touch them.

## Implemented model capabilities

### Geometry and coordinates

- Few long drill-string sections with constant pipe-body OD, ID, mass per length, inertia, elastic properties, and optional tool-joint geometry.
- Tool joints affect slipping radius, adjusted mass/inertia, and hydraulic losses without requiring a spatially resolved joint mesh.
- Few long borehole/casing diameter sections.
- Survey-station trajectory interpolated onto the working grid.
- Mechanical grid includes pipe above RTE; hydraulic/borehole grids begin at RTE.
- Bit depth, bottom-hole depth, block/top-of-string elevation, and active string length are separate states.
- Axial direction and measured depth are positive downward. Signed bit velocity follows this convention. ROP is nonnegative and zero off bottom.

### Mechanics

- Selectable transient, steady-state, or disabled mechanics.
- Axial and torsional behavior with modal damping ratios.
- Regularized kinetic Coulomb friction or static/kinetic Stribeck friction.
- One common well friction coefficient, with tool-joint contact radius used for torque.
- Slips/elevator/top-drive operation support in the interactive simulator, including zero-torque surface control and stand add/remove constraints.
- Pressure-generated structural loads are separated from the surface hook-load sensor reaction; the latter has its own calibrated effective area and guarded observability conditions.

### Hydraulics and mud

- Selectable transient, steady-state, or disabled hydraulics.
- Power-law and Herschel–Bulkley pressure-loss options.
- Six-parameter PVT representation.
- Time-varying inlet density and rheology corrections relative to the reference mud formulation, including measurement pressure and temperature.
- Full-well thixotropic gel buildup/breakdown and optional sub-bit gel-pressure attenuation.
- Tool-joint pressure-loss correction.
- Optional thesis annular correction for rotation, axial clinging, and eccentricity inferred from side force.
- Bit nozzle loss and a separate equivalent BHA/tool pressure-loss restriction. The BHA restriction is length-independent; string and annular distributed efficiencies are length-dependent.
- Float valve is pressure operated. It closes when pressure below exceeds pressure above beyond tolerance and may open early during filling if the upper hydrostatic column counterbalances the lower pressure. It is never forcibly held closed just because a fill operation is active.
- Without a float valve, reverse flow is allowed.
- At pump shutdown, the connected triplex-pump path changes the inlet from prescribed flow to passive atmospheric-pressure supply rather than creating an artificial negative-pressure cavity.
- Internal-string and annular liquid levels and volumes are tracked. Annular auto-fill is selectable.

### Bit/rock models

- Selectable MSE model.
- Selectable Detournay model with Stribeck torque/contact behavior.
- Formation strength uses the last configured value beyond the end of the strength profile.
- Configurable maximum ROP is a numerical safety limit; current UI default is 200 m/h.

### Cuttings

- Chien slip velocity.
- Larsen deposition/transport with the agreed linear inclination blend between 35° and 55°.
- Bassal rotational correction and Jalukar correlations are included.
- Particle size matters; the anonymized playback currently assumes 6 mm where no PSD is available.
- Modes include transient conservative transport, reduced/steady concentration variants, and no cuttings.
- Cuttings do not modify the mud rheology.

### Temperature

- Optional reduced transient heat transfer among internal fluid, drill string, annular fluid, and a geothermal external boundary.
- When transient heat transfer is disabled, supplied internal and annular temperature profiles remain fixed.

### Calibration

- Calibration parameters are packaged in an explicit calibration object consumed by the simulator.
- Streaming calibration detects usable operating windows and retains estimates with uncertainty.
- A shadow-simulator mechanism evaluates candidates without corrupting the live state.
- Mechanical candidates include kinetic friction, static/Stribeck terms, hydraulic force/torque corrections, section mass factors, and guarded surface sensor/tare terms.
- Hydraulic candidates include internal and annular distributed multipliers, bit loss, and equivalent BHA restriction.
- MSE candidates include bit friction and MSE-to-CCS conversion.
- Detournay parameters have their own bit calibration path.
- Section-mass calibration is allowed only while hook load is insensitive to friction. Factors freeze by section as new pipe sections enter. Mechanical friction is bounded to 0.10–0.50.
- Hydraulic calibration must use stable, off-bottom, pressure-confirmed, flow-balanced conditions and must not update continuously while drilling.
- Surface WOB is not accepted literally. The playback combines bias-corrected SWOB with a matched off-bottom hook-load counterfactual according to uncertainty and forces WOB to zero off bottom.

Key calibration files:

- `Calibration.cs`
- `SimulationCalibration.cs`
- `StreamingCalibration.cs`
- `ShadowCalibration.cs`
- `BitCalibration.cs`

## Applications

### Interactive simulator

Run from the repository directory:

```powershell
dotnet run --project .\OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest\OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.csproj
```

Open `http://localhost:5178`.

The dashboard controls axial speed, rotational speed, and inlet flow with configurable ramps. It exposes the physics-mode selections, boundary/profile plots, temperature, liquid levels, top-of-string elevation, bit/bottom depth, ROP, loads, torque, pressures, flows, and operational commands.

### Anonymized calibrated playback

Open `http://localhost:5178/playback` in the same application.

Packaged inputs:

- `CaseData\AnonymizedPlaybackCase.xml`
- `CaseData\AnonymizedPlayback.csv`

The packaged case must remain anonymous. Do not add the real well, field, operator, rig, location, filenames, or calendar timestamps to the assets, UI, logs, tests, or this repository. The original source data exists outside the repository and is sensitive contextual input, not distributable test data.

The playback displays measured and estimated boundary values, calibration estimates and uncertainties, block position, and bit/bottom-hole depth. It saves results every 10 simulated seconds and checkpoints every 60 simulated seconds. UI updates and plot points are deliberately decimated independently of persisted resolution.

## Current playback state: v16

The current persistence files are:

- `results-v16.ndjson`
- `state-v16.json`

They are written under:

`OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest\bin\<configuration>\net8.0\PlaybackResults`

Older playback versions must not be resumed because calibration/state semantics changed. After rebuilding or restarting the dashboard, use **Restart from scratch** for a v16 run.

### Most recent defect and fix

The user observed that measured hook load increased during the first fill-pipe period while estimated hook load remained almost flat. The completion criterion was 5 bar above the density-adjusted static surface-line head for 15 seconds. Changing that criterion earlier was the wrong direction: it could force final reconciliation sooner but could not fix missing gradual mud weight.

Diagnostics added to `PlaybackResult` exposed internal liquid level/volume, float state/flow, and unresolved fill volume. They showed that, before the first real pump event, the model already contained about 1.70 m³ of mud. The cause was connection rebasing: it preserved the liquid interface's absolute measured depth. As bit depth increased during RIH, every new interval below that fixed MD was silently treated as wet, creating fluid without pumping.

The v16 correction is in `Playback\CalibratedPlaybackService.cs` near the connection-rebase block. It preserves wet length upward from the bit instead of absolute interface MD. Newly added pipe therefore remains dry until actually filled. Filling volume and contained-fluid load evolve continuously; the 5 bar/15 s observation gate only confirms transition to established circulation.

Focused v16 results for the first fill interval:

- pre-fill internal volume: approximately 0.04 m³ instead of 1.70 m³;
- volume near full: approximately 3.15 m³;
- estimated hook-load increase over the inspected interval: approximately 1.85 tonf;
- float remains closed until the hydrostatic balance opens it, then passes roughly 6.2 L/s in the inspected sequence;
- the measured net hook-load rise is larger, approximately 4 tonf. Do not “fix” that residual by moving the fill-completion gate. Simultaneous RIH increases annular buoyancy, offsetting part of contained-fluid weight; remaining mismatch should be investigated through load path, tare/mass calibration, and field-signal interpretation.

A regression assertion in `IntegrationTest\Program.cs` now verifies that the string remains essentially dry across pre-pump rebases, that volume accumulates during the first fill, and that estimated hook load rises progressively.

The integration README and playback page were updated to restore and explain the 5 bar/15 s confirmation rule. Do not revert them to the temporary 1 bar/8 s experiment.

## Important playback assumptions

- The surface hook-load channel has empty travelling-equipment weight removed. Elevator and top-drive tares are distinct.
- In-slips estimated surface force is zero; the structural string load remains internal to the simulator.
- This is a floating quad rig. A stand consists of four drill pipes. BLOCKPOS includes rig/heave-compensation and equipment-configuration effects and is not unconditionally equal to top-of-string elevation.
- The top-drive-connected and elevator configurations have different geometry; negative reconstructed elevation can be legitimate.
- The effective bails/elevator length and modeled top-of-string bounds are documented in the anonymized case code.
- The initial accessible bottom for the current RIH segment is approximately 1350 mMD because the raw bottom-depth channel followed bit depth before actual tagging.
- Measured ROP is zeroed off bottom because the source channel was not a valid ROP measurement there.
- The standpipe/rotary-hose column starts empty, becomes filled after first pumping, and then contributes a persistent density-dependent sensor head. That sensor head is separate from downhole frictional loss.
- The source interval has no direct flow-out channel and no downhole pressure telemetry, so internal, annular, bit, and BHA losses are not all independently identifiable. Priors and observability gates matter.

## Known limitations and recommended next work

1. Run the full v16 playback from scratch. Only the focused replay through sample 14,022 has been re-run after the latest liquid-inventory correction.
2. Reassess the remaining first-fill hook-load mismatch without changing completion timing. Separate contained-mud weight, additional annular buoyancy during RIH, steel/string mass calibration, elevator/top-drive tare, and any block/heave configuration transition.
3. Inspect later SPP agreement and BHA-loss calibration using only valid stable off-bottom flow plateaus. The equivalent BHA restriction is essential because RSS/MWD/LWD losses are not represented geometrically.
4. Watch for pressure-derived surface hook-load reactions. Distributed pressure loads and the hook-load sensor reaction are deliberately separate; do not apply standpipe pressure over full pipe area at the top node.
5. Keep fill state mass/volume conservative across any future remeshing/rebase changes. Preserving absolute interface MD is wrong when active string length changes.
6. The full unit-test runner could not connect to `testhost` within either 90 or 180 seconds in the latest environment. This looked like a VSTest host startup/environment problem, not a compile failure. Investigate separately if it persists.

## Verification completed for v16

- Debug build of the integration project: passed with zero warnings and zero errors.
- Focused playback through sample 14,022: passed.
- Pause/checkpoint/resume portion of playback smoke: passed.
- New first-fill inventory/hook-load regression: passed.
- Observed focused speed: about 1.9–2.0× real time in Debug; this is not a Release performance benchmark.
- `dotnet test` for the unit-test project: aborted because VSTest could not connect to the test host, even with a 180-second connection timeout.
- NuGet vulnerability metadata lookup also warned because the restricted environment could not reach `api.nuget.org`; restore/build artifacts were otherwise available.

Useful focused command:

```powershell
dotnet run --no-build -c Debug --project .\OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest\OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.csproj -- --playback-smoke --smoke-samples 14020
```

Headless simulator smoke:

```powershell
dotnet run --project .\OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest\OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.csproj -- --smoke
```

## Safe continuation checklist

1. Read this handover, the design document, both READMEs, and the source around the behavior being changed.
2. Run `git status --short` and preserve all existing/unrelated work.
3. Restart playback from scratch whenever persisted state semantics or calibration parameters change; bump the playback result/state version deliberately.
4. Add a focused regression for each diagnosed field-playback defect.
5. Build an explicit project path and run the smallest relevant smoke before a long full replay.
6. Do not publish a NuGet package, deploy, or expose source-field identity without explicit authorization.

## Suggested first message in the new conversation

> Please read `C:\OSDC\DotNetLibraries\OSDC.DotnetLibraries.General\SIMPLIFIED_TRANSIENT_MODEL_HANDOVER.md` and continue the simplified transient drilling model from the documented v16 state. Inspect the current working tree before changing anything. The next task is: [describe the next observed issue or requested extension].


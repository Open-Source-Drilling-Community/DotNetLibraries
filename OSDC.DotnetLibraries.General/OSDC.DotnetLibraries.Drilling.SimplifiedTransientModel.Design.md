# Simplified Transient Drilling Model Design

## Purpose

This document specifies a .NET library for a reduced-order transient drilling model coupling drill-string axial and torsional mechanics, compressible hydraulics, selectable MSE or Detournay-Stribeck bit-rock interaction, and conservative cuttings transport. The model is intended for operational simulation with a target execution speed of at least ten times real time after calibration and warm-up.

The design deliberately favors a small, deterministic state and a few hundred one-dimensional cells over detailed three-dimensional mechanics or flow. All inputs, outputs, persisted values, calculations, defaults, tolerances, and public engineering metadata use SI units. The simplified model does not accept or emit customary drilling units.

## Scope

The library shall model:

- A drill string assembled from a small number of long sections with constant pipe-body outside diameter, inside diameter, distributed mass, elastic properties, and mass moment of inertia, plus optional repeating tool-joint geometry.
- A trajectory defined by survey stations and interpolated onto a regular measured-depth grid.
- A borehole or casing architecture assembled from long sections of constant diameter.
- Axial and torsional drill-string dynamics with selectable regularized kinetic Coulomb or static/kinetic Stribeck contact friction for the complete well.
- Compressible one-dimensional flow inside the drill string and upward through an equivalent concentric annulus.
- Selectable annular pipe-body loss: the original resultant concentric approximation or thesis correlations for eccentricity, rotation, and axial clinging.
- A selectable power-law or Herschel-Bulkley drilling fluid whose density and rheological parameters depend on pressure and prescribed temperature.
- Prescribed initial temperature profiles inside the drill string and in the annulus, either fixed or advanced by the optional reduced heat-transfer model.
- Selectable MSE-based or Detournay phase-I/phase-II bit-rock interaction; the latter uses a Stribeck contact-friction law.
- Chien slip velocity for irregular cuttings.
- Larsen high-angle cuttings transport, blended linearly between `0.6108652381980153 rad` and `0.9599310885968813 rad` inclination.
- Conservative suspended-cuttings and deposited-bed states.
- Hydraulic area reduction caused by a deposited bed, represented by an equivalent concentric annulus.
- A calibration and warm-up sequence starting at rest with the bit off bottom.

## Excluded Physics

The first version shall not model:

- Lateral drill-string vibration, whirl, bending dynamics, or explicit tool-joint impacts. Repeating tool joints affect contact radius, adjusted inertia, and annular pressure loss without being spatially resolved.
- A resolved eccentric-annulus velocity field or lateral pipe-deflection solution. The optional thesis formulation is a correlation correction on the one-dimensional grid.
- Direct heat-transfer calculations.
- Gas influx, free gas, lost circulation, or multiphase formation flow.
- A separate exact static hydraulic plug/no-flow complementarity solve. Time-dependent thixotropic gel buildup and breakdown are represented through the reduced local structure model described below.
- A cuttings-dependent change of the power-law consistency or flow indices.
- Detailed particle grinding or a complete particle-size-distribution evolution model.
- Full three-dimensional cuttings-bed geometry.
- Mechanical buckling or changing contact topology.

## Coordinates and Sign Conventions

Measured depth, denoted by `s`, increases from the top of the active drill string toward the bit. Drill-string axial displacement and velocity are positive toward the bit. Positive angular velocity is the normal drilling direction and follows the right-hand convention around the local string axis.

The internal hydraulic branch is oriented from the surface inlet to the bit. The annular hydraulic branch is oriented from the bit to the bell nipple. Volumetric flow is positive in the orientation of each branch. This branch-local convention keeps normal circulation positive in both flow equations.

Inclination is measured from vertical. Angles are represented in radians and angular velocities in radians per second. Pressure is absolute pressure in pascals, temperature is absolute temperature in kelvins, length is in metres, time is in seconds, mass is in kilograms, density is in kilograms per cubic metre, force is in newtons, and torque is in newton metres.

The library shall not contain unit-selection settings or public conversion helpers. Values expressed in degrees, revolutions per minute, feet, inches, pounds-force, barrels, gallons per minute, pounds per gallon, or other non-SI units must be converted by the caller before constructing a specification.

## Spatial Model

### Common grid

The model shall build a common measured-depth grid containing:

- Regular trajectory interpolation points.
- Every drill-string section boundary.
- Every borehole or casing section boundary.
- The top of the active string.
- The bottom-hole depth.

The regular grid interval is configurable. Section boundaries shall be inserted exactly even when they do not coincide with a regular grid point. Geometry and invariant coefficients are precomputed during model construction.

The mechanical grid includes the pipe interval above the rotary table, while the borehole, hydraulic, and transport grids start at the rotary-table measured-depth reference. The initial block position determines the length of active pipe protruding above the rotary table. Grid construction shall phase the borehole cells so the bottom borehole element is at least as long as this protruding pipe length. This avoids creating an incompatible short residual element when the material string grid is mapped onto the borehole grid.

The bottom borehole element ends at bottom-hole depth and may contain the initial bit position. The bit is a moving state location, not a requirement to split the static borehole element. Active internal and annular hydraulic control volumes are clipped at the current bit position; the off-bottom part of the bottom borehole element contains no drill string and is inactive for normal circulation until the bit advances into it.

The grid builder shall satisfy all of the following invariants:

- The mechanical string length is consistent with block position and bit depth.
- The borehole grid spans from the rotary-table reference to bottom-hole depth.
- The bit lies at the supplied initial bit depth inside the borehole grid and not below bottom-hole depth.
- The bottom borehole element length is greater than or equal to the active pipe length above the rotary table.
- All cells have strictly positive length.
- Exact geometry and survey breakpoints take precedence over nominal regular spacing.

If these constraints cannot be satisfied within the configured minimum and maximum cell lengths, preparation shall fail with a structured grid-configuration diagnostic rather than silently moving a physical boundary.

The existing Surveying library shall provide minimum-curvature trajectory interpolation. Every grid cell shall store tangent direction, inclination, curvature, vertical-depth change, drill-string geometry, borehole geometry, and initial temperatures for the internal and annular branches.

### Moving string and advancing bit

Mechanical state follows material string nodes. Hydraulic and cuttings states follow measured-depth cells. When drilling advances far enough to cross a grid threshold, the model shall extend the open-hole domain conservatively and initialize the new cell from the configured formation and temperature profiles. Domain extension shall not create or remove fluid or cuttings mass except for the explicit drilled-cuttings source.

At each rebuilt bit depth, the active material-string length remains fixed and the length above the rotary table is `active string length - bit depth`. Drill-string section interfaces are therefore translated from material coordinates into measured depth and inserted as exact hydraulic boundaries unless they approach an existing prepared-grid boundary closely enough to create an acoustically prohibitive cut cell. The exclusion distance is the larger of the configured minimum cell length and 20% of nominal cell length; within it, the prepared boundary represents the hydraulic interface while the mechanical material interface remains exact. Below the initialized bottom-hole depth, the new wellbore diameter is the bit diameter. The terminal cell may straddle the initialized bottom and uses a length-weighted, volume-equivalent squared diameter; this prevents a vanishing cut cell from imposing an impractical acoustic time step immediately after drilling begins. Fully new cells use the bit diameter. Trajectory and both initial-temperature profiles must cover the requested depth; the geothermal profile must cover the maximum drillable depth when transient heat transfer is enabled.

Fluid state remapping preserves the overlap-integrated density/PVT state in the unchanged domain and extrapolates the accepted terminal density into newly exposed moving-boundary volume. Fluid mass removed by contraction or introduced by expansion is recorded as moving-boundary mass transfer, so the whole-system conservation residual remains closed without compressing or dilating the retained fluid merely because the numerical domain changed. Suspended solid volume and packed-bed solid volume are overlap-integrated and conserved independently, and the remapped bed defines the hydraulic open area. Cell-centre pressure is recovered from the PVT model after remapping, while the accepted surface and bit face pressures remain continuous across the instantaneous grid operation. Preserving total fluid mass while changing control-volume size, or replacing a face pressure by its adjacent cell-centre value, would introduce an artificial pressure pulse on every drilling remap. The complete old geometry and all distributed states are restored if the implied density, geometry, cuttings state, or conservation residual is invalid.

## Input Model

### Managed calibration

All parameters intended for estimation are packaged in one immutable `SimulationCalibration`. Its nested groups cover mechanical kinetic/static friction, Stribeck speed, modal damping and hydraulic axial-force correction; internal, annular and bit hydraulic losses; full-well gel buildup/breakdown; and exactly one MSE or Detournay bit-rock parameter variant matching the selected equation. The object includes a stable identity and monotonic revision, applicability scope, standard uncertainties, covariance, and provenance. Instantaneous mud observations and distributed gel, thermal, hydraulic, mechanical and cuttings states are not calibration parameters.

The calibration manager shall enforce proposed-to-accepted-to-active and rejection/supersession transitions. A simulation calibration update is applied as one validated unit at a coupling boundary. It shall preserve distributed state and reject changes to equation variants or separately allocated optional submodels. Every coupled snapshot shall identify the active calibration revision. MSE formation strength used in the equations is the reference profile multiplied by the active positive MSE-to-CCS factor.

`StreamingCalibrationEngine` consumes strictly time-ordered SI signal frames and detects sufficiently long, stable off-bottom hydraulic, off-bottom mechanical-sliding, and on-bottom drilling windows. Window evaluation runs on a bounded ordered background queue and never blocks the live signal-ingestion path. Off-bottom windows estimate hydraulic loss efficiencies or common kinetic mechanical friction from model-provided decompositions/sensitivities. An MSE on-bottom window estimates kinetic bit friction and the MSE-to-CCS factor from measured WOB, torque, ROP, bit speed, and the reference formation-strength profile. The Detournay estimator combines at least three distinct stable phase-II plateaus to identify intrinsic specific energy, cutting-weight coefficient, characteristic contact length, and kinetic contact friction; it retains contact strength, bit constant, static friction, and Stribeck shape from the active calibration. The torque fit includes the known speed-dependent Stribeck and viscous contributions. Each accepted result carries analytical standard uncertainties and source-window provenance, while failed or under-excited fits leave the active calibration unchanged. Static/Stribeck stick-slip estimation remains outside this increment.

When shadow validation is configured, analytical estimation produces an accepted candidate but does not directly activate it. The coupled simulator exposes an opaque deep checkpoint containing all distributed and lumped states. Two independently constructed, topology-compatible shadow instances restore separate copies at the same live synchronization boundary. The active and candidate shadows then replay subsequent complete coupling inputs, including time-varying inlet mud and temperature data, while their predictions are compared with available synchronized measurements using the supplied standard uncertainties. Activation requires a configurable minimum holdout duration, sample and observation counts, relative normalized-RMS improvement, an absolute candidate-RMS limit, and successful solver execution. Shadow construction and replay run on a bounded ordered worker. The production simulator is mutated only after the holdout passes and the atomic calibration callback succeeds.

The streaming calibration increment consumes strictly ordered synchronized signal frames. Stable-window detection executes on the ingestion thread, while completed immutable windows enter a bounded ordered background queue. Initial estimators cover off-bottom hydraulic plateaus and sliding mechanical friction. They require measurement uncertainty plus model-derived loss decomposition or load sensitivity, propagate analytical fit uncertainty into the candidate object, attach source-window provenance, and never change the simulator unless acceptance and activation policy permits it. Future bit estimators shall reuse the same window contract for steady on-bottom and stick-slip data.

### Initialization geometry

Initialization shall require three independent SI lengths:

- Block position in metres in the declared rig coordinate relative to the rotary-table reference.
- Bit measured depth in metres from the rotary-table reference.
- Bottom-hole measured depth in metres from the rotary-table reference.

The block-position convention shall state which direction is positive and how its value maps to active pipe length above the rotary table. Any fixed kinematic offset between the block measurement point and the top of the active drill string shall be part of the rig geometry specification and expressed in metres.

The initial bit-off-bottom clearance is derived as:

```text
clearance = bottom_hole_depth - bit_depth
```

Preparation shall require strictly positive clearance. The active drill-string length, block position, and bit depth shall be mutually consistent within a configurable SI length tolerance.

### Drill-string section

Each section shall provide:

- Start and end measured depth.
- Outside and inside diameters.
- Distributed mass or material density.
- Young modulus `E`.
- Poisson ratio `nu`.
- Distributed mass moment of inertia or sufficient geometry and density to calculate it.

An optional repeating tool-joint specification provides outside diameter, inside diameter, tool-joint length, average joint pitch, and hydraulic eccentricity. The tool-joint outside radius is the Coulomb contact radius. A geometry-based adjusted polar-inertia helper shall preserve the supplied distributed mass and length-weight pipe-body and tool-joint annular areas and polar radii; callers may instead provide an authoritative adjusted distributed inertia directly.

Shear modulus shall be calculated as:

```text
G = E / (2 * (1 + nu))
```

The library shall reject inconsistent redundant inputs, such as a supplied distributed mass that differs materially from the value calculated from density and geometry when both are declared authoritative.

### Tool-joint annular pressure loss

For a section with repeating tool joints, the annular solver shall add the Enfis/Simoes local loss from the supplied thesis and homogenize it over the average joint pitch. The selected rheology supplies `tau_y` (`0` for Power Law) and effective viscosity:

```text
delta_p_TJ = alpha_rot * 2*f_TJ*(rho*v_relative^2/d_hyd,TJ)*5*l_TJ
gradient_TJ = delta_p_TJ / average_joint_pitch
```

The tool-joint hydraulic diameter is the local wellbore diameter minus the tool-joint outside diameter. Rotation uses the length-weighted effective pipe diameter in the Taylor number. The correlation is evaluated within its stated Reynolds and Taylor envelope; extrapolated inputs are clamped and diagnosed. This is a distributed correction on the existing concentric annular grid, not an explicit short-cell representation of every joint.

### Eccentric rotation and clinging alternative

`ThesisEccentricRotationClinging` shall evaluate thesis equations 21-29 as a selectable alternative to the original resultant-velocity pipe-body loss. The concentric power-law pressure gradient is evaluated at:

```text
v_effective = v_bulk + Kt * v_pipe
Kt = 1/(2*ln(D_pipe/D_hole)) + (D_pipe/D_hole)^2/(1-(D_pipe/D_hole)^2)
```

The applicable laminar or turbulent Haciislamoglu eccentricity multiplier is then applied, with Reynolds-based interpolation through transition. The Ullrigg rotation multiplier is applied from the Taylor number and generalized Reynolds number. Inputs outside the stated correlation envelopes are diagnosed and clamped where the correlation requires a bounded argument.

The coupled mechanics shall estimate a three-dimensional side-force direction from submerged transverse weight and effective tension acting through the trajectory curvature vector. Stable nonzero side force means the string is supported by its contact diameter. The pipe-body normalized eccentricity is capped by:

```text
e_max = (D_hole - D_contact) / (D_hole - D_pipe)
```

where `D_contact` is tool-joint OD when repeating tool-joint geometry is available and pipe OD otherwise. Vertical cells, negligible side force, and cells adjacent to a reversal in side-force direction shall use zero eccentricity. This deliberately avoids inventing lateral displacement dynamics in the reduced axial/torsional model.

### Borehole section

Each borehole or casing section shall provide its measured-depth interval, internal diameter, and optional equivalent roughness. The bit diameter defines the newly drilled open-hole diameter unless a separate over-gauge value is supplied.

### Trajectory

Survey stations shall contain strictly increasing measured depth, inclination, and azimuth. Positions may be supplied or completed using the existing Surveying library. The simulation shall use local North-East-Depth geometry and measured depth in SI metres.

### Fluid

The complete drilling fluid shall be represented by:

- Six effective bulk-mud PVT coefficients.
- Power-law consistency index `K(p,T)` in `Pa.s^n`.
- Power-law flow index `n(p,T)`.
- Optional Herschel-Bulkley yield stress `tau_y(p,T)` in Pa.
- Optional pressure and temperature validity ranges.
- A minimum effective shear rate used only to regularize zero-shear evaluation.

Cuttings concentration shall not modify `K` or `n` in the first version.

### Cuttings

Cuttings configuration shall contain:

- Solid density.
- Representative equivalent diameter.
- Sphericity.
- Bed packing fraction.
- Deposition relaxation time.
- Erosion relaxation time.
- Maximum bed-area fraction.
- A cuttings-generation factor multiplying drilled bulk volume.

A later extension may replace the representative diameter with a small weighted size distribution without changing the conservation model.

### Fixed and transient temperature profiles

The internal and annular temperature profiles shall be piecewise-linear functions of measured depth. They are evaluated on the common grid at construction. With no heat-transfer option, both fields remain fixed during calibration, warm-up, and production simulation.

The optional reduced transient model adds one temperature state for internal fluid, drill-string steel, and annular fluid in every hydraulic cell. It applies finite-volume axial advection to the two fluids, axial conduction to all three domains, internal-fluid/steel and steel/annular radial exchange, and annular exchange with an imposed piecewise-linear geothermal temperature boundary. The initial pipe temperature is the local mean of the two input fluid profiles. Constant SI thermal properties and heat-transfer coefficients are supplied explicitly. Temperature affects PVT, rheology, and material-transport correlations through the existing pressure-temperature property interfaces. The thermal state follows hydraulic checkpoint and domain-remap semantics. Detailed radial formation storage, viscous dissipation, and mechanical heat generation are outside this reduced model.

### Boundary schedules

Production inputs shall be time schedules for:

- Surface axial velocity.
- Surface angular velocity.
- Inlet volumetric flow rate at surface conditions.
- Annular outlet pressure, atmospheric by default.
- Formation strength versus bit measured depth.

Each schedule segment shall explicitly select step or linear-ramp behavior. The warm-up shall end at the first production flow and rotation values whenever possible. A deliberate axial-velocity change may occur at production time zero.

## Fluid Properties

### Six-parameter bulk-mud PVT model

Bulk drilling-fluid density shall be:

```text
rho(p,T) = A + B*T + (C + D*T)*p + (E + F*T)*p^2
```

The coefficients shall be expressed so that pressure in pascals and temperature in kelvins produce density in kilograms per cubic metre.

The isothermal density derivative is:

```text
drho_dp = C + D*T + 2*(E + F*T)*p
```

The model is admissible only where `rho > 0` and `drho_dp > 0`. The effective isothermal bulk modulus is:

```text
K_bulk = rho / drho_dp
```

Construction shall reject configured operating ranges that produce nonpositive density, nonpositive compressibility, or non-finite values.

### Power-law and Herschel-Bulkley rheology

Shear stress shall follow:

```text
tau = K(p,T) * abs(gamma_dot)^n(p,T) * sign(gamma_dot)
```

Effective viscosity is used only as a derived numerical quantity:

```text
mu_eff = K(p,T) * max(abs(gamma_dot), gamma_dot_min)^(n(p,T) - 1)
```

The model shall validate `K > 0` and `0 < n <= 1`. Values outside the configured pressure and temperature domain shall either be rejected or clamped according to an explicit configuration policy; silent extrapolation is not allowed.

### Time-varying inlet mud formulation

The mud report defines the reference six-parameter PVT and pressure-temperature rheology. A runtime inlet observation contains density, consistency index, flow index, optional yield stress, and the pressure and temperature of the measurement, all in SI. The density difference shall be represented by a bounded incremental HGS/barite proportion relative to a configured HGS PVT model. Rheology observations shall adjust the reference formulation at the measurement condition while retaining its pressure-temperature dependence: use a logarithmic multiplier for positive `K`, a logit-space shift for bounded `n`, and a logarithmic multiplier for positive Herschel-Bulkley yield stress.

These compact formulation coordinates shall be transported as mud-mass-weighted conservative tracers through the internal string, bit, and annulus. Each hydraulic cell shall reconstruct its local PVT and rheology from the advected formulation before density inversion, acoustic and loss evaluation, and dependent material-transport calculations. Grid remapping, checkpoint rollback, and domain growth shall preserve these coordinates. Non-reference formulation transport requires transient hydraulics. Suspended or deposited cuttings shall not alter mud rheology.

### Full-well thixotropic gel state

Every internal and annular hydraulic cell may carry gel age plus fast and slow structure fractions. When local resultant shear is below a configured threshold, age increases and excess yield strength follows supplied first and second gel measurements with a bounded long-time strength. When shear exceeds the threshold, fast and slow fractions decay with separate time constants. Internal shear uses axial fluid/pipe relative motion; annular shear combines axial relative motion with circumferential pipe motion. The resulting excess gel strength is added locally to the generalized-rheology yield stress. Gel state shall participate in atomic checkpoint/rollback and domain remapping and is available only with transient hydraulics. This model does not replace the signed zero-flow loss with an exact static plug complementarity solution.

The optional Herschel-Bulkley model adds `tau_y(p,T) >= 0`:

```text
tau = (tau_y + K*abs(gamma_dot)^n)*sign(gamma_dot)
mu_eff = tau_y/max(abs(gamma_dot), gamma_dot_min)
         + K*max(abs(gamma_dot), gamma_dot_min)^(n-1)
```

At exactly zero shear the reported signed shear stress is zero. This avoids choosing an arbitrary direction inside the static yield surface.

## Hydraulic Model

### Conservation equations

Each hydraulic branch shall use cross-sectionally averaged, compressible one-dimensional mass and momentum conservation. In branch coordinate `x`:

```text
partial(rho*A)/partial(t) + partial(rho*Q)/partial(x) = S_m

partial(rho*Q)/partial(t)
  + partial(rho*Q^2/A)/partial(x)
  = -A*partial(p)/partial(x)
    + rho*A*g_x
    - F_wall
    + S_momentum
```

`A` is the current open flow area and `Q` is volumetric flow in the branch orientation. Normal operation has no distributed mass source in either liquid branch. Moving-boundary and geometry terms shall be included consistently in `S_m` and `S_momentum` when axial string movement changes displaced annular volume.

### Selectable transient or steady hydraulics

`HydraulicDynamicsMode.Transient` is the default and retains compressible storage, fluid inertia, acoustic subcycling, and pressure-wave propagation. `HydraulicDynamicsMode.SteadyState` instead removes the time derivatives and directly integrates the internal and annular pressure profiles from prescribed surface flow and annular outlet pressure at each coupling interval. `HydraulicDynamicsMode.Disabled` advances only the synchronized clock and freezes every hydraulic state; boundary and coupled-state updates are ignored. Independently enabled heat transfer may evolve from the frozen flow and density fields without feeding back into pressure.

An initialized transient state at exact hydraulic and mechanical rest remains an equilibrium: with zero prescribed inlet flow, zero face flow, zero wall motion, and unchanged cuttings fields, the solver advances only enabled thermal and sub-bit gel states and does not manufacture a pressure wave from numerical flux reconstruction. Thermal and gel evolution retain the normal stable substepping and PVT update. Any boundary motion, residual face flow, or material-field change returns immediately to the full transient mass and momentum update.

The steady calculation shall retain local PVT and rheology, gravity, axial and rotational wall motion, eccentricity, tool-joint losses, deposited-bed area, suspended-cuttings mixture density, current temperature fields, and the calibrated bit restriction. It shall report the instantaneous fluid inventory but shall not claim transient mass-storage or surge/swab behavior. Transient heat transfer may use the steady face flows and shall trigger a second pressure-profile evaluation after its temperature update. The transient sub-bit gel-pressure attenuation model is incompatible with steady hydraulics and shall be rejected during specification validation.

### Wall losses

The uncalibrated wall-loss model shall use a documented generalized Reynolds-number correlation for power-law pipe and concentric-annulus flow with continuous laminar, transitional, and turbulent behavior. The annulus is represented by the thin slot of gap `(D_o - D_i)/2` with hydraulic diameter `D_o - D_i`; the generalized Reynolds number uses the nominal wall shear rate `8V/D` (pipe) or `12V/(D_o - D_i)` (annulus), so that the laminar Darcy factors are exactly `64/Re` and `96/Re`. Herschel-Bulkley loss shall use apparent consistency `K_app = K + tau_y/gamma_MR^n` at the geometry-corrected Metzner-Reed shear rate, retaining the same continuous regime treatment. It shall reduce exactly to the power-law law when `tau_y=0`. A dimensionless multiplier shall be applied separately to:

- Internal drill-string distributed loss.
- Annular distributed loss.

The annular correlation shall include the local axial and tangential wall speeds produced by the mechanical model. These speeds affect wall shear but do not make the annulus geometrically eccentric.

Correlation selection and transition limits shall be isolated behind an internal strategy so they can be regression-tested independently. The selected equations and their validity ranges shall be copied exactly from the authoritative thesis or published correlation during implementation; generated values shall not depend on property-name heuristics.

### Surge and swab

Axial drill-string movement shall displace annular fluid. The annular branch shall therefore use fluid velocity relative to the moving inner wall when calculating transport and wall shear. The internal branch shall account for the moving pipe only where it changes control-volume geometry or boundary flux.

### Equivalent annulus with a cuttings bed

For a geometric annular area `A_annulus` and deposited-bed area `A_bed`, the open area is:

```text
A_open = A_annulus - A_bed
```

The equivalent concentric annulus shall preserve `A_open` and the drill-string outside diameter. Its equivalent outer diameter is:

```text
D_outer_equivalent = sqrt(D_pipe^2 + 4*A_open/pi)
```

The equivalent hydraulic diameter is the difference between this diameter and the pipe outside diameter. The model shall stop with a structured pack-off result before `A_open` becomes nonpositive or falls below the configured minimum open-area fraction.

### Suspended-cuttings density contribution

Suspended cuttings shall modify mixture density by volume averaging:

```text
rho_mix = (1 - phi_s)*rho_fluid + phi_s*rho_cuttings
```

They shall not modify the power-law `K` or `n` parameters.

The mixture density shall be used for annular momentum, hydrostatics, wall-loss density dependence, acoustic step estimation, and drill-string displaced-mass loading. Mud density from the PVT state remains the conserved hydraulic mass and the transported mud mass-flux density. The calibrated bit restriction uses mud density because cuttings are generated after the fluid crosses the bit, while bit-flow inertia includes the annular mixture contribution.

### Bit restriction

The internal and annular branches shall be joined by a calibrated bit restriction:

```text
delta_p_bit = K_bit * rho_bit * Q_bit * abs(Q_bit)
```

`K_bit` includes nozzle area and discharge effects in one nonnegative coefficient. Reverse flow may be calculated mathematically but shall be rejected when the configured operating mode prohibits it.

### Hydraulic boundary conditions

The surface inlet shall prescribe volumetric flow. The annular outlet shall prescribe absolute pressure. Inlet pressure and outlet flow are results. The solver shall not accept simultaneous prescribed inlet flow and inlet pressure.

## Mechanical Model

### Axial and torsional state

Each material node shall carry:

- Axial displacement and velocity.
- Angular displacement and velocity.

Each element shall derive axial strain, tension, torsional strain, and torque. Elastic forces use `EA`; elastic torques use `GJ`.

### Distributed balances

The continuous equations represented by the spatial discretization are:

```text
m_prime * partial^2(u)/partial(t)^2
  = partial(N_axial)/partial(s)
    + f_gravity
    + f_buoyancy
    + f_pressure
    + f_contact_axial
    + f_damping_axial

I_prime * partial^2(theta)/partial(t)^2
  = partial(T_torsion)/partial(s)
    + torque_contact
    + torque_damping
```

where:

```text
N_axial = E*A_string*partial(u)/partial(s)
T_torsion = G*J*partial(theta)/partial(s)
```

Pressure-induced end forces and buoyancy shall use the hydraulic pressure and density fields from the most recent coupling exchange.

Circulating fluid also drags on the pipe walls. With the flowing pressures in the end forces alone, the friction pressure drop in the bore would act on the bore area and spuriously lower the hook load. The fluid load therefore also contains distributed axial wall shear. Per element it is the friction pressure gradient that the hydraulic solver applied in the cell (signed, positive for flow toward the bit relative to the pipe, with the friction multipliers included) times the flow area times the element length:

```text
q_wall = f_internal*A_internal + k*f_annulus*A_annulus      (downward positive)
```

Bore friction acts wholly on the pipe, so it cancels the friction part of the bore end forces exactly: pumping changes the hook load only through the annulus, by `-(A_outside + k*A_annulus)*dp_friction,annulus`. The pipe's share `k` of the annular wall friction is the Lamb laminar Newtonian concentric-annulus split, `k = 1/(2 ln(D_hole/D_pipe)) - r^2/(1 - r^2)` with `r = D_pipe/D_hole` (it tends to 1/2 for a thin slot). Local losses (tool joints, pack-off, bed) are inside the solver gradient and take the same split; the bit and BHA restrictions are internal and are already covered by the end forces. Moving-pipe viscous drag follows from the relative velocity the solver uses; the Couette shear that pipe motion alone puts on the pipe wall in the annulus, `2*pi*mu*V/ln(D_hole/D_pipe)` per length for a Newtonian fluid (0.59 N/m at 1 m/s for 0.05 Pa.s, 0.127 m pipe in a 0.216 m hole), is not added. The laminar split `k` is used for every flow regime. No wall shear is applied to the pipe where the annulus liquid level is below the element. Nozzle jet thrust, eccentricity, rotation and non-Newtonian shear localization are not modelled. The hydraulic axial-force multiplier scales the wall shear together with the end forces.

### Selectable transient, steady, or disabled mechanics

`MechanicalDynamicsMode.Transient` is the default and retains the inertial balances, modal damping, and average-acceleration Newmark integration. `MechanicalDynamicsMode.SteadyState` instead removes acceleration and modal-damping terms and solves the elastic axial and torsional equilibrium at each coupling interval. The top axial and angular velocities advance the rigid string position. When the on-bottom solve prescribes ROP at the bottom, axial velocity is interpolated along material coordinate and the equilibrium reaction supplies WOB. The steady torsional speed is the prescribed top speed throughout the string, while elastic twist supplies torque reactions. `MechanicalDynamicsMode.Disabled` advances only the synchronized clock, freezes all mechanical and bit-rock state, and ignores subsequent axial, rotational, load, and contact commands.

In steady mode, a change in equilibrium elastic deformation affects force and torque but is not interpreted as off-bottom bit transport. Bit depth advances from the steady bottom axial velocity. Contact friction and its static active set remain part of the equilibrium solve. The coupling scheduler performs one steady mechanical balance per synchronization interval instead of transient mechanical subcycling.

### Contact normal load

The local distributed contact normal load shall be calculated from the resultant transverse load required to constrain the string to the prescribed trajectory. With measured depth `s` increasing downhole, unit tangent `t`, effective tension `T` (negative in compression), submerged weight per length `w` and the downward unit vector `g`, balancing a curved string element gives the soft-string result (Johancsik, Friesen and Dawson, 1984; Sheppard, Wick and Burgess, 1987):

```text
N' = | T*dt/ds + w*(g - (g.t)*t) |
   = sqrt( (T*dI/ds - w*sin(I))^2 + (T*sin(I)*dA/ds)^2 )
```

where `I` is inclination and `A` is azimuth. The weight and tension loads are added as vectors, not as magnitudes. In a build (`dI/ds > 0`) under tension, the tension load points to the high side and relieves the weight load; in a drop it adds to it; in a turn it acts at right angles to it. In compression the tension load reverses. The result is a magnitude and is never negative. The curvature vector `dt/ds` has the magnitude of the interpolated survey curvature and the direction of the change of tangent between the neighboring grid cells; the same vector is used for the thesis eccentricity side force. The effective tension is the one of the last accepted mechanical step.

The first version assumes the string remains in contact wherever this constrained-string calculation produces a nonzero normal load. It does not solve changing lateral clearance or buckling contact.

### Selectable contact friction

The default `RegularizedKineticCoulomb` option uses one dimensionless kinetic Coulomb coefficient `mu_k` for the complete well and for the resultant axial and circumferential contact-slip vector.

For axial velocity `v` and local tangential surface speed `r_contact*omega`:

```text
v_slip = sqrt(v^2 + (r_contact*omega)^2)
chi = sqrt(
    (v/v_epsilon_axial)^2
    + (r_contact*omega/v_epsilon_tangential)^2)
regularization = tanh(chi)

f_contact_axial
  = -mu*N_contact*regularization*v/max(v_slip, v_floor)

torque_contact
  = -mu*N_contact*r_contact*regularization
      *(r_contact*omega)/max(v_slip, v_floor)
```

This formulation uses the same coefficient and contact capacity for axial and rotational sliding. The two regularization speeds only account for the different numerical resolution normally required for axial and circumferential velocity; they are not independent friction coefficients. `v_floor` is a numerical division safeguard set far below both regularization speeds. At exactly zero slip this default law returns zero contact friction.

The optional `StaticKineticStribeck` law adds a dimensionless static coefficient `mu_s >= mu_k`, a static velocity threshold `v_static`, and a critical Stribeck slip speed `v_s`. A node whose resultant axial/circumferential speed is no greater than `v_static` is a stick candidate. Its required contact force and torque are calculated from the elastic, damping, and applied-load equilibrium with the acceleration terms omitted. With contact torque converted to circumferential force at `r_contact`, the node remains fixed only when:

```text
sqrt(F_required^2 + (T_required/r_contact)^2) <= mu_s*N_contact
```

The constraint holds axial and angular displacement and velocity simultaneously. If the combined demand exceeds this capacity, the node is released and sliding uses:

```text
v_slip = sqrt(v^2 + (r_contact*omega)^2)
mu(v_slip) = mu_k + (mu_s - mu_k)*exp(-v_slip/v_s)
```

The same resultant direction and tanh numerical regularization shown above are applied to the Stribeck sliding capacity. This regularization is not a second friction coefficient. The stick/release decision uses the unregularized static capacity, so numerical smoothing cannot create static support above `mu_s*N_contact`.

### Modal damping

Axial and torsional damping shall be configured as independent dimensionless modal damping ratios. The time integrator shall convert these ratios into consistent discrete damping operators. Damping shall never be represented as an undocumented force coefficient with ambiguous units.

### Top boundary

The top boundary shall prescribe axial and angular velocity from the active warm-up phase or production schedules. Top force and top torque are calculated outputs used for calibration and diagnostics.

## Bit Rock Interaction

### Off-bottom state

When bit clearance is positive, weight on bit and torque on bit are zero. Bit axial and angular movement follow the free mechanical boundary subject to fluid, gravity, and elastic forces.

### MSE on-bottom state

Mechanical specific energy is:

```text
MSE = T_bit*omega_bit/(ROP*A_bit) + WOB/A_bit
```

Formation confined compressive strength is related to MSE by:

```text
CCS = eta_bit*MSE
```

Bit torque follows the calibrated sliding-friction relationship:

```text
mu_bit = mu_ref * exp(-alpha_ref*CCS)
T_bit = mu_bit * D_bit * WOB * sign(omega_bit)
```

Combining these relationships gives:

```text
ROP = mu_bit*D_bit*WOB*omega_average
      / (CCS*A_bit/eta_bit - WOB)
```

`omega_average` is a moving average over a configurable short window. The implementation shall require:

```text
CCS*A_bit/eta_bit - WOB >= denominator_margin
```

It shall clamp ROP to the configured nonnegative maximum and return a diagnostic whenever a clamp or denominator protection is active. Reverse drilling is outside scope.

Bit contact shall be detected from calculated bit position relative to bottom-hole depth. Bottom-hole depth advances by integrating ROP only while the bit is on bottom.

### Detournay-Stribeck on-bottom state

The alternative normal-mode drag-bit model uses the Detournay scaled variables:

```text
w = W/[a*(1-rho)]
t = 2*T/[a^2*(1-rho^2)]
d = 2*pi*ROP/omega_average
```

Here `a` is bit radius and `rho` is the inner/outer bit-radius ratio. The cutting and contact contributions are:

```text
w_c = zeta*epsilon*d
t_c = epsilon*d

phase I:  w_f = kappa*sigma*d
phase II: w_f = ell*sigma
```

The transition occurs at `d_star = ell/kappa`. `epsilon` and `sigma` are in Pa, `ell` and `d` are in m, and `zeta`, `kappa`, `rho`, and the bit constant `gamma` are dimensionless. The original kinetic-Coulomb contact relationship is replaced by:

```text
mu(abs(omega)) = mu_k
  + (mu_s - mu_k)*exp[-(abs(omega)/omega_s)^p]
  + c_v*abs(omega)
t_f = mu(abs(omega))*gamma*w_f
```

`c_v` is in s/rad and the two angular speeds are in rad/s. The signed reaction torque is regularized by `tanh(omega/omega_regularization)`. ROP uses the same trailing positive-angular-speed average as the MSE model. Zero and reverse rotation do not drill.

Phase III begins when cuttings accumulation causes contact area to grow beyond the fully mobilized wear-flat state. Its response depends on loading path and cleaning conditions, which are not state variables in this simplified bit law. `MaximumDepthOfCutPerRevolution` therefore represents the supplied phase-III onset and must be no smaller than `d_star`; exceeding it clamps the phase-I/II response and emits `DETOURNAY_DEPTH_OF_CUT_CLAMP`.

`SimulationSpecification` accepts either `BitRockSpecification` or `DetournayBitRockSpecification`, never both. `CoupledSimulation` creates the selected implementation behind `BitRockInteractionModel`, so the existing atomic on-bottom iteration, geometry remap, cuttings source, and rollback behavior are shared.

## Cuttings Transport

### Chien slip velocity

The particle Reynolds number is:

```text
Re_p = rho_fluid*abs(v_slip)*d_particle/mu_effective
```

For particle sphericity `psi`, Chien drag is:

```text
C_D = 30/Re_p + 67.289*exp(-5.030*psi)
```

For the default `psi = 0.8`, the second term is approximately `1.25`. Effective power-law viscosity shall be evaluated at settling shear rate:

```text
gamma_dot_settling = abs(v_slip)/d_particle
```

The terminal slip speed is the positive solution of the particle force balance. A safeguarded scalar root solver shall enforce the published applicability range `0.001 <= Re_p <= 10000`; values outside this range shall produce a diagnostic and use the nearest validated boundary only when the configured extrapolation policy permits it.

The axial component of gravitational slip is obtained by projection on the local wellbore tangent.

### Larsen inclination blending

Let inclination from vertical be `I`, and define the SI angular limits:

```text
I_35 = 0.6108652381980153 rad
I_55 = 0.9599310885968813 rad
w_Larsen = clamp((I - I_35)/(I_55 - I_35), 0, 1)
```

Below `I_35`, no persistent low-side bed source is calculated. Between `I_35` and `I_55`, Larsen critical transport velocity, transport capacity, deposition, and erosion contributions are multiplied by `w_Larsen`. At and above `I_55`, the full Larsen model applies.

Chien slip continues to apply at all inclinations. The blend affects bed formation and subcritical transport, not the basic particle-fluid slip calculation.

The implementation shall document that the Larsen experimental basis is high-angle flow and shall report when diameter, fluid, or particle values are outside the published experimental envelope.

The published Larsen CTFV and subcritical-flow bed equations use customary-unit empirical coefficients and Bingham-plastic rheology from a 5 in. eccentric flow loop. The simplified generalized-rheology model converts values only at the correlation boundary and evaluates apparent viscosity at `5*V_crit/(D_hole-D_pipe)`. It shall emit a diagnostic identifying this concentric adaptation. The steady Larsen relation `A_bed = A_ann*(1-Q/Q_crit)` defines the equilibrium bed target; packing fraction converts that geometric area into deposited solid area for conservative exchange.

### Conservative two-state model

For each annular cell, suspended and deposited solid volume per measured-depth length are:

```text
M_suspended = A_open*phi_suspended
M_bed = A_bed*phi_packing
```

They obey:

```text
partial(M_suspended)/partial(t)
  + partial(v_cuttings*M_suspended)/partial(x)
  = S_bit - R_deposition + R_erosion

partial(M_bed)/partial(t)
  = R_deposition - R_erosion
```

Larsen transport velocity and annular concentration define a local suspended transport capacity `M_capacity`. The exchange rates are:

```text
R_deposition
  = w_Larsen*max(0, M_suspended - M_capacity)/tau_deposition

R_erosion
  = w_Larsen*min(
      M_bed/dt,
      max(0, M_capacity - M_suspended)/tau_erosion)
```

In the discrete implementation, `M_capacity` is calculated from the locally conserved total solid area and the blended Larsen equilibrium-bed target. This makes deposition and erosion equal-and-opposite internal transfers, including when the available local solids are insufficient to reach the predicted steady bed.

The discrete implementation shall limit both rates by available mass and preserve nonnegative suspended concentration and bed area. Erosion cannot remove more bed mass than exists. Deposition cannot exceed suspended mass. Exchange between states shall conserve solid volume to round-off tolerance.

### Cuttings source at the bit

While drilling:

```text
S_bit = generation_factor*A_bit*ROP
```

The source is inserted into the first annular transport cell. No cuttings are generated off bottom or while ROP is zero.

### Selectable transient, steady, or disabled transport

`CuttingsTransportMode.Transient` is the default and retains the conservative two-state equations, transport memory, deposition, and erosion described above. The reduced steady modes instead impose the current bit-rock solids production rate `Q_rock` at every annular cell without accumulating a transported inventory:

```text
SteadyNoSlip:  phi_i = Q_rock / (-u_fluid,i*A_open,i)
SteadySlip:    phi_i = Q_rock / (-u_cuttings,i*A_open,i)
u_cuttings,i = u_fluid,i + v_slip,i*cos(I_i)
```

The signs follow the measured-depth convention: positive velocity is downward, so the denominator is the local upward volumetric carrying capacity. `SteadyNoSlip` does not evaluate settling. `SteadySlip` evaluates Chien slip locally and may reuse it for the configured correlation refresh interval. Neither steady mode calculates deposition or erosion; a supplied deposited bed is retained as fixed hydraulic geometry. A producing state shall be rejected when any cell has nonpositive upward capacity or requires `phi_i >= 1`. Generated and outlet solid volumes are equal by definition, so the steady transport residual is zero.

`CuttingsTransportMode.NoCuttings` disables the transport system entirely. It produces no suspended-cuttings profile, no bed evolution, and no cuttings contribution to hydraulic mixture density.

### Frozen transport during warm-up

During calibration and warm-up:

- Suspended concentration is fixed in every cell.
- Bed area is fixed in every cell.
- Cuttings advection, deposition, erosion, and bit generation are disabled.
- The frozen fields continue to affect mixture density and equivalent open annular area.
- They do not modify power-law rheology.

## Calibration

The library implementation separates the boundary-command sequence from parameter estimation. `WarmUpStateMachine` identifies the conditioning phases and accepted steady behavior, while `ModelCalibration` consumes application-selected plateau samples with measurement uncertainty. This permits the same calibration functions to be used with measured steady-state datasets or with the dummy movement sequence without coupling the numerical library to a data-acquisition system.

### Calibrated parameters

The calibration result shall contain:

- One common mechanical kinetic Coulomb coefficient for the complete well. When the optional Stribeck law is selected, its static coefficient and characteristic speed are configured inputs.
- Internal hydraulic-loss multiplier.
- Annular hydraulic-loss multiplier.
- Bit restriction coefficient.

Bit-rock parameters are configured inputs and are not calibrated during the off-bottom warm-up.

### Required measurements

Hydraulic separation requires measured volumetric flow and enough pressure measurements to distinguish the three losses:

- Surface internal pressure.
- Internal pressure immediately above the bit.
- Annular pressure immediately above the bit.
- Annular outlet pressure.

When internal downhole pressures are unavailable, calibration shall require multiple steady flow rates or shall fix one or more hydraulic parameters. It shall reject an underdetermined calibration instead of returning arbitrary factors.

Mechanical calibration uses time series of top torque and hook-load during rotation, pick-up, and slack-off. Measurement uncertainty or explicit residual scales shall provide objective weights.

### Mechanical objective

The one common kinetic Coulomb coefficient shall be fitted jointly across all accepted sliding samples:

```text
J(mu) = sum(rotation samples, ((T_model - T_measured)/sigma_T)^2)
      + sum(axial samples, ((F_model - F_measured)/sigma_F)^2)
```

The search shall be bounded to a configured physical interval. Calibration output shall report torque and force residuals separately, the combined objective, accepted sample intervals, parameter bounds, and whether the optimum lies on a bound.

Rotation primarily identifies the torque response. Pick-up and slack-off add axial evidence and reveal whether the one-coefficient model is adequate. A successful optimization shall not hide a failed residual acceptance test.

### Hydraulic objective

When all four pressure measurements are available at a known steady flow, the three pressure differences identify internal distributed loss, bit loss, and annular distributed loss. Calibration shall remove hydrostatic contributions before solving for nonnegative multipliers and restriction coefficient.

Measurements from several flow rates shall be combined by weighted least squares. Calibration shall report residual pressure for every segment and flow plateau.

## Warm Up State Machine

### Initial rest state

Warm-up starts with:

- The bit off bottom with positive configured clearance.
- The supplied block position, bit depth, and bottom-hole depth already reconciled with the prepared grid.
- Zero axial and angular velocity.
- Zero volumetric flow.
- Hydrostatic internal and annular pressure profiles consistent with the PVT and fixed temperature profiles.
- Static elastic axial strain supporting effective string weight and pressure forces.
- Zero torsional strain unless trapped torque is explicitly added by a later extension.
- User-supplied suspended-cuttings concentration and bed area fields, frozen for the complete warm-up.

### Sequence

The state machine shall execute:

1. Ramp inlet volumetric flow to the first production flow or calibration flow.
2. Wait for the hydraulic steady criterion.
3. Calibrate the identifiable hydraulic coefficients from the accepted pressure and flow plateau.
4. Ramp surface rotation to the calibration rotational speed.
5. Wait for the torque dwell criterion and retain the accepted rotation interval.
6. Ramp rotation to zero and wait for the configured stop criterion.
7. Move upward at the calibration axial speed.
8. Detect the first hook-load dwell interval satisfying the pick-up stability criterion.
9. Record displacement from pick-up start as `D_stable`.
10. Continue upward until total displacement reaches `1.5*D_stable`.
11. Reverse and move downward to the original top-of-string position.
12. Retain accepted pick-up and slack-off intervals.
13. Fit the common kinetic Coulomb coefficient jointly to torque and force observations.
14. Restore the first production rotation value when it is nonzero.
15. Restore the first production axial velocity when preconditioning at that velocity is requested; otherwise stop at the original position.
16. Wait for the final steady or periodic-steady criterion.
17. Preserve the complete distributed state, reset time to zero, enable cuttings transport, and activate production boundary schedules.

The sequence shall stop safely if configured travel, bit-clearance, force, torque, pressure, or time limits are reached.

### Steady criteria

Every dwell criterion shall use a configurable window and require both a small trend and a bounded peak-to-peak or standard-deviation measure. Separate criteria shall be available for:

- Inlet and downhole pressure.
- Flow imbalance.
- Top torque.
- Hook-load.
- Axial and angular acceleration norms.
- Total mechanical-energy drift.

Persistent bounded oscillations may satisfy a periodic-steady criterion when their mean, amplitude, and dominant period remain stable for the configured number of periods.

### Provisional defaults

Defaults are starting values for validation and remain overridable:

| Parameter | Provisional default |
| --- | ---: |
| Flow and speed ramp duration | 5 s |
| Torque dwell window | 10 s |
| Hook-load dwell window | 10 s |
| Final dwell window | 20 s |
| Maximum warm-up duration | 900 s |
| Relative steady trend tolerance | 0.1% per dwell window |
| Relative peak-to-peak tolerance | 0.5% |
| Axial friction regularization speed | 0.0001 m/s |
| Tangential friction regularization speed | 0.0001 m/s |
| Axial modal damping ratio | 0.01 |
| Torsional modal damping ratio | 0.01 |
| Cuttings density | 2650 kg/m3 |
| Representative cuttings diameter | 0.005 m |
| Cuttings sphericity | 0.8 |
| Bed packing fraction | 0.60 |
| Deposition relaxation time | 30 s |
| Erosion relaxation time | 30 s |
| Maximum bed-area fraction | 0.80 |
| Bit angular-speed averaging window | 0.1 s |

Defaults shall be centralized, versioned, and included in calculation diagnostics. Validation tests may justify changing them before the first package release.

## Coupling and Time Integration

### Coupling order

The solver shall use adaptive predictor-corrector multirate coupling:

1. Advance mechanics using the most recent hydraulic pressure and density fields.
2. Evaluate bit contact, bit reactions, ROP, and domain growth.
3. Conservatively remap suspended cuttings and deposited bed, then remap fluid density onto the same rebuilt domain while accounting for moving-boundary fluid mass transfer.
4. Advance cuttings transport using the current hydraulic field and drilled-rock source, unless transport is frozen for warm-up.
5. Update bed-reduced equivalent annular geometry and advance hydraulics using updated wall motion and the current fixed or transient temperatures.
6. Compare the starting and predicted hydraulic loads. When their relative change exceeds the configured tolerance, restore the synchronization boundary and repeat the interval while interpolating hydraulic mechanical loads from the starting state to the predicted state.
7. Exchange the corrected pressure, density, flow, transport, and bit states at the synchronization boundary.

Caller intervals larger than the configured maximum hydraulic-mechanical coupling interval are partitioned internally. The entire caller interval remains atomic even though it contains several corrected synchronization intervals. Predictor work is included in performance diagnostics but does not count as another accepted external state.

### Numerical methods

The reference implementation shall use:

- A lumped finite-element or finite-difference mechanical system with an unconditionally stable, second-order implicit integrator suitable for modal damping.
- A conservative finite-volume hydraulic discretization with bounded nonlinear iterations.
- A conservative, positivity-preserving finite-volume transport scheme.
- Safeguarded scalar root solving for Chien slip velocity and other local monotonic closures.

The mechanical, hydraulic, and transport steps shall be independently configurable. The scheduler may subcycle mechanics within hydraulics and hydraulics within transport. Output sampling shall not constrain solver time steps.

Every accepted step shall enforce finite values, positive density, valid open area, nonnegative cuttings states, and configured residual limits. A rejected step shall retry with a smaller time step or return a structured failure when the retry budget is exhausted.

## Public Library Design

### Package and namespace

The proposed package and namespace are:

```text
OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
```

The implementation project shall target the repository's current .NET target and follow its nullable-reference and packaging conventions. A separate unit-test project and a minimal example project shall be added when implementation begins.

### Main immutable specifications

The public input model should use immutable records or read-only interfaces representing:

- `SimulationSpecification`
- `TrajectorySpecification`
- `DrillStringSpecification`
- `DrillStringSection`
- `WellboreSpecification`
- `WellboreSection`
- `BulkMudPvtModel`
- `PowerLawRheologyModel`
- `FixedTemperatureProfiles`
- `CuttingsSpecification`
- `BitRockSpecification` or `DetournayBitRockSpecification`
- `CalibrationSpecification`
- `WarmUpSpecification`
- `BoundarySchedules`
- `NumericalOptions`

Every public quantity shall state its SI unit in XML documentation. Ambiguous bare tuples and unlabelled arrays shall not be used in the public API. Public property names shall use physical names rather than encoded customary-unit suffixes. Input validation shall assume SI and shall not guess units from value magnitude.

### Lifecycle

The high-level lifecycle shall be:

```csharp
ValidationResult Validate(SimulationSpecification specification);

PreparedSimulation Prepare(SimulationSpecification specification);

WarmUpResult CalibrateAndWarmUp(
    PreparedSimulation simulation,
    CalibrationMeasurements measurements,
    CancellationToken cancellationToken = default);

StepResult Advance(
    PreparedSimulation simulation,
    double targetTime,
    CancellationToken cancellationToken = default);
```

`PreparedSimulation` is stateful and not thread-safe. Independent instances are deterministic and may run concurrently. Validation and preparation shall not mutate caller-owned collections.

### State snapshots

A snapshot shall expose time and read-only arrays for:

- Measured depth.
- Internal and annular pressure, density, flow, and temperature.
- Axial and angular displacement and velocity.
- Axial force and torque.
- Contact normal load and friction components.
- Suspended-cuttings concentration.
- Bed area and open annular area.
- Block position, bit depth, bottom-hole depth, clearance, WOB, bit torque, bit axial speed, bit angular velocity, and ROP, all in SI units.

Snapshots shall be available at requested output times without exposing mutable solver buffers.

### Diagnostics and failures

Expected failures shall use stable diagnostic codes rather than exceptions. Examples include:

- Invalid geometry or nonmonotonic survey.
- Invalid PVT or rheology range.
- Underdetermined calibration.
- Calibration residual outside tolerance.
- Warm-up travel or time limit.
- Failure to reach steady regime.
- Bit-model denominator margin violation.
- Chien or Larsen applicability warning.
- Pack-off or minimum-open-area violation.
- Nonlinear solver failure.
- Conservation residual outside tolerance.

Programming errors and impossible internal invariants may throw exceptions.

## Verification

### Unit verification

Focused tests shall cover:

- PVT density, derivative, compressibility, and invalid ranges.
- Power-law and Herschel-Bulkley shear, zero-shear regularization, and zero-yield equivalence.
- Survey interpolation and section-boundary insertion.
- Grid phasing from block position, bit depth, bottom-hole depth, and pipe protrusion above the rotary table.
- Rejection of inconsistent initialization geometry and an undersized bottom borehole element.
- Axial and torsional wave propagation in uniform strings.
- Modal damping decay against analytical single-mode solutions.
- Resultant Coulomb direction in pure axial, pure rotational, and combined motion.
- Hydrostatic equilibrium in vertical and deviated wells.
- Pipe and annular steady pressure loss.
- Bit restriction pressure loss.
- Surge and swab sign and magnitude.
- Chien roots in laminar, transitional, and turbulent slip regimes.
- Larsen weighting at `0.6108652381980153 rad`, an intermediate inclination, and `0.9599310885968813 rad`.
- Deposition and erosion bounds and exact local mass exchange.
- MSE ROP, off-bottom behavior, zero angular velocity, and denominator protection.
- Detournay phase-I/phase-II decomposition, Stribeck transition, phase-III onset clamp, reverse rotation, and automatic model selection.
- Warm-up state transitions, dwell detection, reversal displacement, and cancellation.

### Conservation verification

Every scenario shall report cumulative residuals for:

- Fluid mass.
- Cuttings solid volume.
- Axial momentum.
- Angular momentum.
- Mechanical energy where no damping or friction is configured.

Transport tests shall prove that suspended plus deposited solid volume changes only through bit generation and boundary flux.

### Integrated scenarios

The initial validation suite shall include:

1. Vertical uniform well, Newtonian limit `n = 1`, no cuttings.
2. Deviated uniform well with pure rotation and common Coulomb friction.
3. Pick-up and slack-off warm-up returning to the initial position.
4. Flow ramp with bit, internal, and annular pressure measurements.
5. Bit contact and constant-strength drilling.
6. High-angle suspended transport above critical velocity.
7. Subcritical deposition followed by erosion after increasing flow and rotation.
8. Inclination traversal through `0.6108652381980153 rad` and `0.9599310885968813 rad` without discontinuous states.
9. Bed-area reduction approaching the configured pack-off threshold.
10. A representative 6 to 10 km well used for performance qualification.

Reference values shall come from analytical solutions, the supplied thesis equations, published Chien and Larsen examples, or independently reviewed high-resolution calculations.

## Performance Acceptance

Performance is measured only after calibration and warm-up. The primary acceptance test shall simulate one hour of production operation in no more than six minutes on a documented reference CPU.

The benchmark shall use:

- A 6 to 10 km measured-depth well.
- A regular grid spacing representative of the intended operational use.
- Multiple drill-string and borehole sections.
- Coupled mechanics and hydraulics.
- Enabled cuttings transport and bed exchange.
- Time-varying surface speed, rotation, and flow schedules.
- Output sampling representative of a real application.

The benchmark report shall include cell count, accepted and rejected steps, subsystem time steps, nonlinear iterations, allocations, peak memory, conservation residuals, and wall-clock time. Passing speed without passing accuracy and conservation criteria is not acceptable.

Implementation shall precompute invariant geometry, reuse buffers, avoid per-step allocations, use linear-time banded operations, and decouple output sampling from integration steps. Optimization shall follow profiling and shall not weaken model validation or conservation checks.

## Implementation Sequence

Implementation should proceed in the following increments:

1. Immutable input contracts, validation, grid construction, and temperature/PVT evaluation.
2. Uncoupled axial and torsional mechanics with damping and common Coulomb friction.
3. Internal and annular hydraulics with prescribed flow, pressure outlet, and bit restriction.
4. Loose hydraulic-mechanical coupling including pressure forces, buoyancy, surge/swab, rotation, and axial wall speed.
5. Off-bottom warm-up state machine and joint mechanical/hydraulic calibration.
6. Selectable MSE or Detournay-Stribeck bit-rock interaction and advancing hole depth.
7. Chien slip and conservative suspended transport.
8. Larsen blending, deposition, erosion, and equivalent bed-reduced annulus.
9. Integrated validation, conservation reporting, profiling, and the ten-times-real-time benchmark.
10. NuGet metadata, README, example, API documentation, and release verification.

Each increment shall build and test independently. Public API stability is expected only after the integrated validation cases have passed.

## References

- API Recommended Practice 13D, drilling-fluid rheology and hydraulics guidance, including pressure-temperature density correlations.
- S. F. Chien, "Settling Velocity of Irregularly Shaped Particles," SPE 26121, SPE Drilling and Completion, 1994.
- T. I. Larsen, A. A. Pilehvari, and J. J. Azar, "Development of a New Cuttings-Transport Model for High-Angle Wellbores Including Horizontal Wells," SPE 25872, SPE Drilling and Completion, 1997.
- R. Teale, "The Concept of Specific Energy in Rock Drilling," International Journal of Rock Mechanics and Mining Sciences, 1965.
- R. C. Pessier and M. C. Fear, "Quantifying Common Drilling Problems with Mechanical Specific Energy and a Bit-Specific Coefficient of Sliding Friction," 1992.
- F. E. Dupriest and W. L. Koederitz, "Maximizing Drill Rates with Real-Time Surveillance of Mechanical Specific Energy," 2005.
- H. U. Caicedo and W. M. Calhoun, bit-specific sliding-friction and mechanical-efficiency ROP formulation, 2005.
- E. Detournay, T. Richard, and M. Shepherd, "Drilling response of drag bits: Theory and experiment," International Journal of Rock Mechanics and Mining Sciences 45 (2008), 1347-1360, doi:10.1016/j.ijrmms.2008.01.010.
- E. Cayeux, supplied thesis revision 2 version 20, drilling-fluid, transient mechanics, bit-rock, calibration, and cuttings-transport formulations.

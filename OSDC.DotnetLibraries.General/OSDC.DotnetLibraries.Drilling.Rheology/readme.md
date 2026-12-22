# OSDC.DotnetLibraries.Drilling.Rheology

Drilling-fluid rheology and frictional pressure losses in pipes and annuli. SI units throughout: shear rate in 1/s, shear stress and yield stress in Pa, viscosity in Pa·s, consistency in Pa·sⁿ, pressure gradient in Pa/m, lengths in m, density in kg/m³, pressure in Pa and temperature in K. All types are immutable or stateless and thread-safe.

The package is shared by `Simulator4nDOF` and NORCE `Models`. It brings together the commonlib `NORCE.RheologicalModel` corrections of December 2026 and the NORCE Models extensions (Reed–Pilehvari roughness, interpolation between fits).

Version `1.0.0` was the first stable release; `0.1.0-alpha` and `0.2.0` were pre-releases for review.

**1.1.0** makes the exact laminar solution faster, with unchanged results:
- `ILaminarFlowCurve.Evaluate` returns τw and n′ from one solve. Calling `WallShearStress` and then `FlowBehaviourIndex` solves twice.
- `IRheologicalLaw.NominalShearRate` gives γ̇N(τw) directly. Robertson–Stiff overrides it with a closed form that needs one power function per iteration of the flow-curve solve instead of seven.
- `ConduitFriction.Evaluate` uses both.

Together they made a Robertson–Stiff laminar solve 2 to 5 times faster than in 1.0.0.

**1.1.1** makes the exact laminar solve faster again, with no API change. The wall shear stresses agree with 1.1.0 to roundoff.
- The Newton iteration starts from a power-law Rabinowitsch–Mooney estimate for the Robertson–Stiff and Herschel–Bulkley laws, instead of from the middle of a doubled bracket. This estimate is exact for Newtonian and power-law fluids.
- Each iteration takes γ̇w from the same power function as γ̇N, so it needs one power function instead of two. The Herschel–Bulkley `NominalShearRate` also no longer calls a power function for τw^(k+1).
- The solve stops once the Newton step is below 1e-12 of τw − τy, since one more step would change it by less than roundoff. It still stops earlier if the relative γ̇N residual falls below 1e-15.

In NORCE Models' `FrictionModelCostBenchmarks`, a Robertson–Stiff laminar solve through `Evaluate` now costs the same as Models' own Newton solver, 250–330 ns. With 1.1.0 it was about 40 % slower. The Herschel–Bulkley all-regime friction call costs 25–40 % less than with 1.1.0.

**1.2.0** adds least-squares fits of the Robertson–Stiff and Quemada laws, `RheogramFitting.FitRobertsonStiff` and `FitQuemada`. `RheogramFit` has a new property, `Converged`. Nothing else changes.

**1.3.0** adds corrections of rheometer readings, `CouetteRheometer` and `RheometerCorrection`. Nothing else changes.

**1.4.0** follows the method of Reed and Pilehvari (1993) for transitional and turbulent flow (`ConduitFrictionMethod.ReedPilehvari`, the default). Laminar flow is unchanged.
- An annulus is treated as a pipe of the effective diameter Deff = Dh·2n′/(2n′ + 1). Its Reynolds number is 8ρv²/τw, 2/3 of the one on the hydraulic diameter used up to 1.3.0, and the relative roughness is ε/Deff instead of ε/Dh. Turbulent friction in an annulus rises by about 8 % for water and 10 to 15 % for typical muds; with rough walls the roughness adds more than before. In a pipe, fully turbulent friction is unchanged.
- The transition follows the Churchill blend of Reed and Pilehvari instead of the Guillot limits. It starts at f·Re = 16.1 (Re = 2100 for a Newtonian fluid in a pipe), and the regime limits and the friction in the transition change.
- `ConduitFlow` reports the Reynolds number of the method and a new `TurbulenceWeight`.
- A new option, `TurbulentFlowIndexRule.WallStress`, takes n′ at the actual turbulent wall shear stress. The default is still n′ of the laminar flow at the same velocity (`LaminarWallStress`).

`Evaluate(…, roughness, ConduitFrictionMethod.HydraulicDiameter)` gives the results of 1.3.0.

**1.4.1** lowers the smallest flow-behaviour index in the transitional and turbulent friction from 0.2 to 0.1 (`MinimumDodgeMetznerFlowBehaviourIndex`), the floor used with the Reed–Pilehvari method. Results change only where n′ of the flow is below 0.2, mainly muds with a high yield stress at low velocity, with both methods and in `DarcyFrictionFactor`. There the turbulent friction factor is lower, and with `ReedPilehvari` the transition starts at a higher Reynolds number.

1.4.1 also makes `ReedPilehvari` faster in laminar flow, with bit-identical results. The Churchill blend needs the turbulent factor, an iterative Dodge–Metzner solve, as soon as the transitional factor fTr is not negligible against the laminar fL. Up to 1.4.0 that was from fTr/fL = 0.01, about Re = 590 for n′ = 0.6. Since fTr/fL ≤ 0.046 makes the turbulent share (f1/fL)¹² smaller than half the spacing of doubles at 1, the result there is exactly fL, so the solve now starts at 0.046, about Re = 980. With a tabulated flow curve a laminar call in that range costs about 65 ns instead of 520 ns. 6.9 million results, including regime, Reynolds number and turbulence weight, are the same bit for bit as before.

**1.4.2** makes the turbulent friction factor faster, in `DarcyFrictionFactor` and therefore in both methods. The Dodge–Metzner equation is now solved by Newton's method directly from the Hanks–Ricks estimate, keeping a bracket from the iterates, instead of first bracketing the root from that estimate, which cost more than the Newton steps themselves. With smooth walls a step needs one logarithm instead of three exponentials and logarithms. For Reynolds numbers from 2000 to 600 000, n′ from 0.2 to 1 and relative roughness up to 10⁻³, `DarcyFrictionFactor` costs about 125 ns with smooth walls and 175 ns on average over smooth and rough walls, instead of 400 ns, and `ReedPilehvariDarcyFrictionFactor` 255 ns instead of 460 ns. The results agree with 1.4.1 to within 3·10⁻¹² relative over 93 000 values with n′ from 0.001 to 2, Re from 0.1 to 10⁹ and relative roughness up to 3.6. The only other changes are 32 factors that 1.4.1 left undefined (`Numeric.UNDEF_DOUBLE`) because it did not find the root, all with n′ above 1.9 and Re below 400. 1.4.2 finds them, taking a step in ln x when Newton's step would make x negative. Of the `ReedPilehvariDarcyFrictionFactor` values only one changes, from undefined to the laminar 64/Re.

**1.5.0** adds a third, reduced method, `ConduitFrictionMethod.ApparentPowerLaw`: the friction of `HerschelBulkleyWallLoss` in OSDC.DotNetLibraries.Drilling.SimplifiedTransientModel, which is written for speed (see *The reduced method* below). For Herschel–Bulkley, power-law, Bingham and Newtonian laws it gives the results of that package within 2·10⁻¹⁵, and a turbulent call costs about 145 ns instead of 400 ns with `ReedPilehvari`. Nothing else changes.

**1.6.0** adds a gel strength that builds up at rest and breaks down in flow, `GelModel` and `GelState`. Nothing else changes.

## Contents

### Rheological laws (`IRheologicalLaw`)

| Class | Law | Parameters |
|---|---|---|
| `NewtonianLaw` | τ = μ·γ̇ | μ > 0 |
| `BinghamPlasticLaw` | τ = τy + μp·γ̇ | τy ≥ 0, μp > 0 |
| `PowerLaw` | τ = K·γ̇ⁿ | K > 0, n > 0 |
| `HerschelBulkleyLaw` | τ = τy + K·γ̇ⁿ | τy ≥ 0, K > 0, n > 0 |
| `RobertsonStiffLaw` | τ = A·(γ̇ + C)^B, τy = A·C^B | A > 0, B > 0, C ≥ 0 |
| `QuemadaLaw` | τ = η∞·γ̇·((1 + x)/(χ + x))², x = (γ̇/γ̇c)^p | η∞ > 0, γ̇c > 0, χ ≥ 0, monotone τ |

Each law gives `ShearStress`, `ShearStressDerivative`, `ApparentViscosity`, `YieldStress`, the inverse `ShearRate`, the Rabinowitsch–Mooney moments `ShearStressMoment`, and the nominal wall shear rate `NominalShearRate` = (k + 2)·I_k/τw^(k+1) that the laminar solutions evaluate. τ is odd in γ̇. Constructors reject invalid parameters with `ArgumentOutOfRangeException`; a yield stress below zero by no more than `Numeric.DOUBLE_ACCURACY` (fitting roundoff) is taken as zero.

The Herschel–Bulkley family and Robertson–Stiff have closed-form inverses and moments, and Robertson–Stiff also a closed-form `NominalShearRate`. Close to the plug limit (γ̇w < C/100) Robertson–Stiff falls back to the numerical moment, since the closed-form terms nearly cancel there. Quemada uses a safeguarded Newton inverse and adaptive Gauss–Kronrod moments.

### Fits from the DrillingFluid microservice

`RheologicalFitParameters` mirrors the microservice's `GenericRheologicalModel`. `ToLaw()` turns it into a law and corrects the misleading names: `…ViscosityInfty` is K (μp for Bingham), `…ConsistencyIndex` is the exponent, and Robertson–Stiff's τy, C, B give A = τy/C^B.

**Quemada caution:** the microservice's own Quemada fit and display evaluate η∞·((1 + x)/(χ + x))², without the factor γ̇. Parameters fitted with that expression do not describe the Quemada law here (nor commonlib's). Check such fits before use.

### Laminar flow (`ILaminarFlowCurve`)

The wall shear stress τw as a function of the nominal wall shear rate γ̇N (8v/D in a pipe, 12v/Dh in the narrow slot that represents an annulus, Dh = Do − Di). The relation does not depend on the conduit size, so one curve per law and shape serves every conduit.

- `ExactLaminarFlowCurve`: Rabinowitsch–Mooney, pipe γ̇N = 4·I₂/τw³, slot γ̇N = 3·I₁/τw², exact for every law. n′ = 1/(c·γ̇w/γ̇N − (c − 1)), c = 4 (pipe) or 3 (slot). The inverse is solved for τw − τy by a safeguarded Newton iteration, which starts from a power-law estimate for the Robertson–Stiff and Herschel–Bulkley laws. It stops when the relative residual in γ̇N falls below 1e-15 or the Newton step falls below 1e-12 of τw − τy.
- `TabulatedLaminarFlowCurve`: built once from the exact curve on a logarithmic grid (default 1e-6 to 1e6 1/s, 20 points per decade), monotone cubic Hermite in ln(τw − τy) against ln γ̇N, with power-law tails beyond the grid. For repeated evaluation.

At γ̇N = 0 the wall stress is 0; the limit γ̇N → 0⁺ is τy.

When both τw and n′ are needed, call `Evaluate(γ̇N)`, which returns a `LaminarFlowCurvePoint`. The exact curve then solves once and the tabulated curve interpolates once.

### Friction (`ConduitFriction`)

`ConduitFriction.Evaluate(flowCurve, conduit, density, meanVelocity, roughness)` returns a `ConduitFlow`: pressure gradient, wall shear stress τw = (Dh/4)·dp/ds, regime, Reynolds number, n′, the laminar gradient and the turbulence weight. Odd in velocity. Two more arguments select the method, `ConduitFrictionMethod`, and where turbulent flow takes n′, `TurbulentFlowIndexRule` (below). A third, reduced method, `ApparentPowerLaw`, is described after them.

`ReedPilehvari` and `HydraulicDiameter` take laminar flow from the flow curve, use the Reed–Pilehvari form of the Dodge–Metzner equation for turbulent flow, 1/√f = −4·log10(0.27·ε/D + 10^(0.1/n′^1.2)·(Re·f^(1 − n′/2))^(−1/n′^0.75)), and base f on the hydraulic diameter, dp/ds = 2f·ρv²/Dh. They differ in the annulus and in the transition:

| | `ReedPilehvari` (default) | `HydraulicDiameter` (up to 1.3.0) |
|---|---|---|
| Reynolds number | ρ·v·Deff/μw = 8ρv²/τw in pipes and annuli, with Deff = D·4n′/(3n′ + 1) (pipe) or Dh·2n′/(2n′ + 1) (slot) and μw = τw/(8v/Deff); laminar f = 16/Re in both | Metzner–Reed on the hydraulic diameter: 8ρv²/τw (pipe), 12ρv²/τw (slot); laminar λ = 64/Re or 96/Re |
| Relative roughness D | Deff | Dh |
| Transition | Churchill blend: f1 = (fTr⁻⁸ + fT⁻⁸)^(−1/8), f = (fL¹² + f1¹²)^(1/12) with fL = 16/Re, fTr = C(n′)·Re², C(n′) = 9.4·10⁻⁹/(4.767 − 2.167n′)² | L + w·max(0, T − L), with T at ReT inside the transition, w = (Re − ReL)/(ReT − ReL) |
| Regime limits | laminar while f·Re ≤ 16.1; turbulent once f is within 1 % of fT | Guillot (1990): ReL = 3250 − 1150n′, ReT = 4150 − 1150n′ |
| `TurbulenceWeight` | 1 − (fL/f)¹², the turbulent share of the blend; at most 0.072 in laminar flow | w |

τw in the Reynolds numbers is the laminar wall stress at the same velocity; the friction factor is never below the laminar one. For n′ ≥ 2, beyond the correlation, the laminar gradient is kept. `EffectiveDiameter`, `ReedPilehvariReynoldsNumber`, `ReedPilehvariTransitionCoefficient` and `ReedPilehvariDarcyFrictionFactor` give the parts of the Reed–Pilehvari method; `DarcyFrictionFactor` the turbulent factor alone.

With the Reynolds number of an annulus at 2/3 of the one on the hydraulic diameter, the Reed–Pilehvari method agrees with the "equivalent diameter" that Jones and Leung (1981) found for turbulent Newtonian flow in smooth annuli. Guillot (*Well Cementing*, eq. 4-158) and Pilehvari and Serth (2009) use the same factor. Singhal, Shah and Jain (2005) found the hydraulic diameter closer to their CFD for Newtonian turbulent flow, so the choice is not settled; `HydraulicDiameter` keeps the earlier one.

For the example mud of Reed and Pilehvari, τ = 14 + 0.281·γ̇^0.792 lbf/100 ft² at 12 ppg, the method puts the start of the transition in a 12-1/4 by 5 in annulus at 1970 gpm (the paper: 1910 gpm with its Exlog annulus correlation; `HydraulicDiameter`: 1563 gpm) and gives 0.096 psi/ft in 4.276 in drill pipe at 600 gpm (the paper: 0.099).

#### The reduced method

`ApparentPowerLaw` is the friction of `HerschelBulkleyWallLoss` in OSDC.DotNetLibraries.Drilling.SimplifiedTransientModel. It uses the law, not its flow curve, and needs no iteration:
- The law is replaced by a power law Ka·γ̇ⁿ through its stress at the wall shear rate of that power law, γ̇w = γ̇N·(3n + 1)/(4n) in a pipe and γ̇N·(2n + 1)/(3n) in a slot. n is the flow-behaviour index of a Herschel–Bulkley law (1 for Bingham and Newtonian), so Ka = K + τy/γ̇wⁿ. Other laws, which that package does not cover, take n as the local slope d ln τ/d ln γ̇ of the law at γ̇N, at least 0.1.
- Metzner–Reed Re on the hydraulic diameter (8ρv²/τw in a pipe, 12ρv²/τw in an annulus), laminar Darcy factors 64/Re and 96/Re, and the Guillot limits with n.
- Turbulent: Dodge–Metzner for smooth walls with the constant 0.395, three Newton steps from 1/√f = 10. The roughness is not used, and `TurbulentFlowIndexRule` has no effect.
- Transition: the Darcy factor linear in Re from 64/ReL (96/ReL) to the turbulent factor at ReT.

With a yield stress its laminar friction is lower than that of the flow curve, by about 10 % for typical muds, since the stress is taken at the wall shear rate of the power law. Unlike the other methods it can give a friction below the laminar one at the same velocity: in an annulus with n ≤ 0.5 the friction can fall as the flow rate rises between the regime limits, by up to about 20 % below the laminar friction with n = 0.3.

- `YieldPressureGradient`: 4τy/Dh, the gradient needed to start a yield-stress fluid from rest. Sticking at zero velocity is left to the caller.

Where turbulent flow takes n′, and the consistency K′ that goes with it, matters when n′ varies along the flow curve, as with a yield stress:

| `TurbulentFlowIndexRule` | n′ and K′ taken at | Background |
|---|---|---|
| `LaminarWallStress` (default) | the wall shear stress of laminar flow at the same velocity | No iteration on n′. Pilehvari, Serth and Lagad (2001) recommend it because it matched most of their flow-loop data better. Also used by Karimi Vajargah et al. (2017). n′ is raised to 0.1 (0.2 up to 1.4.0). The only choice up to 1.3.0. |
| `WallStress` | the actual wall shear stress of the turbulent flow, solved together with f | The Dodge–Metzner method as Reed and Pilehvari (1993) and Guillot in *Well Cementing* (Nelson and Guillot, 2nd ed. 2006, eq. 4-140 to 4-143) describe it. Used for Herschel–Bulkley fluids in annuli by Kelessidis et al. (2011). n′ is raised to 0.36, the lowest value Dodge and Metzner tested. |

With a yield stress, `WallStress` gives a higher n′ and normally 10 to 20 % more turbulent friction, more just above the transition. The limit 0.36 is needed with it: with a lower one, some muds with a high yield stress have two solutions and the friction jumps by up to about 50 % at one velocity. The regime, the Reynolds number and n′ in `ConduitFlow` are those of the laminar flow at the same velocity with both rules. For the example mud of Reed and Pilehvari in drill pipe, `WallStress` gives 0.117 psi/ft, 18 % above the paper's 0.099 psi/ft, and `LaminarWallStress` 0.096 psi/ft.

In an annulus with a mud of Kelessidis et al. (2011), the default is 9 % low to 5 % high against their measured friction from 3.5 to 5.5 L/s, and 30 % low at 2.9 L/s, where the method has the flow in transition (Re = 2900); `WallStress` is 3 to 19 % high from 3.5 L/s.

Time per call, Herschel–Bulkley in an annulus at 0.5–4.5 m/s: 0.58 µs with the defaults, 0.96 µs with `WallStress` (`HydraulicDiameter`: 0.46 and 0.70 µs).

`WallStress` also uses the flow curve at a higher nominal shear rate than 8v/D or 12v/Dh. For ordinary muds it stays below 5e5 1/s, inside the default range of `TabulatedLaminarFlowCurve`; for a fluid with a very small consistency it can go far beyond, where the table extends its end slope.

References: Reed and Pilehvari, SPE 25456 (1993); Pilehvari, Serth and Lagad, SPE 71403 (2001); Dodge and Metzner, AIChE J. 5 (1959) 189; Churchill, Chem. Eng. 84 (Nov. 7, 1977) 91; Jones and Leung, J. Fluids Eng. 103 (1981) 615; Kelessidis, Dalamarinis and Maglione, J. Pet. Sci. Eng. 77 (2011) 305; Karimi Vajargah et al., AADE-17-NTCE-042 (2017); Singhal, Shah and Jain, SPE 94280 (2005).

Differences from commonlib: the pipe Reynolds number uses the exact laminar wall stress rather than commonlib's approximate equivalent power-law Kp; the annulus is the same narrow slot.

### Interpolation between fits (`FitConditionInterpolation`)

Fits measured at several pressures and temperatures. Compute the quantity (for example the friction at a given velocity) with each neighbouring fit and interpolate the results, rather than the parameters. Linear in temperature along each measured pressure level, then linear in pressure; bilinear when the fits form a grid. Beyond the measured range each step extends the end segment by at most one spacing and holds the result within ½ to 2 times the nearest end value, constant beyond. The pressure is floored at 0. `FitsUsed` lists the (at most four) fits a point needs.

### Rheogram fits (`RheogramFitting`)

Deterministic least-squares fits to (γ̇, τ) pairs, returning the law and χ²:

- `FitNewtonian`: μ = Στγ̇/Σγ̇².
- `FitBingham`: least-squares line; τy < 0 gives the Newtonian fit with τy = 0.
- `FitPowerLaw`: least squares in τ, grid and golden-section search over n in [0.01, 2].
- `FitHerschelBulkley`: Mullineux's method as commonlib's `FitToFast`; τy < 0 gives the least-squares power law with τy = 0.

- `FitRobertsonStiff`: A, B and C, with 0.01 ≤ B ≤ 2 and C ≥ 0. Started from the best points of a coarse grid. Under 1 ms per fit.
- `FitQuemada`: η∞, γ̇c, p and χ, with 0 ≤ χ ≤ 1 and 0.01 ≤ p ≤ 1 (shear-thinning), within the limit where τ does not decrease with γ̇. Started from the best points of a coarse grid. About 5 ms per fit.

No fit returns a negative yield stress or uses random numbers. The last two use a bounded Levenberg–Marquardt search. `Converged` is false when it stopped at its iteration limit; this happens mostly for Quemada fits of power-law-like data, where γ̇c runs off towards infinity while the curve hardly changes.

**Quemada parameters** can be poorly determined although the curve is not: with six rheometer speeds, γ̇c, p and η∞ trade off. Four readings are fitted exactly, noise included. Use the fitted stresses in the measured range rather than the parameters, and do not rely on the curve below the lowest rate.

### Rheometer corrections (`CouetteRheometer`, `RheometerCorrection`)

A concentric-cylinder rheometer such as the Fann 35 measures a torque at each speed. The usual conversion to shear rate and stress assumes a Newtonian fluid. For drilling muds it gives too low shear rates and too high stresses, most of all at the lowest speeds.

`RheometerCorrection.Correct(rheometer, angularSpeeds, torques)` returns the corrected flow curve at the bob and the Herschel–Bulkley law fitted to it. Other laws can be fitted to the same flow curve with `RheogramFitting`.

```csharp
double[] speeds = new[] { 3.0, 6.0, 100.0, 200.0, 300.0, 600.0 }.Select(rpm => rpm * Math.PI / 30.0).ToArray(); // rad/s
CorrectedRheogram? corrected = RheometerCorrection.Correct(CouetteRheometer.FannR1B1, speeds, torques);          // N·m
```

- **Shear rate** (Krieger and Elrod 1953; Skadsem and Saasen 2019): from Ω = ½∫γ̇(τ)/τ dτ across the gap, also when part of the gap is unyielded.
- **End effect** (Lac and Parry 2017): τ = T/(2π·r₁²·L·(1 + φ)), with their φ(n, B), B = τy/(K·Ωⁿ), for the Fann 35 combinations R1B1, R1B2 and R1B5. They are recognised by their dimensions. Other rheometers use the constant given to the constructor.
- **φ is the whole end effect.** It replaces the conventional 0.064 and must not be applied on top of it. Stresses that were converted with a constant factor, including dial readings converted with 0.511 Pa per degree, already contain it. Convert them back with `CouetteRheometer.Torque(shearStress, 0.064)`.
- **Limits:** φ was fitted at low Reynolds number and for fluids without thixotropy. `Correct` returns null when no Herschel–Bulkley law fits the readings, for example when the torque falls with the speed.

References: Krieger and Elrod, J. Appl. Phys. 24 (1953) 134; Skadsem and Saasen, Appl. Rheol. 29 (2019) 173, doi 10.1515/arh-2019-0015; Lac and Parry, J. Rheol. 61 (2017) 833, doi 10.1122/1.4986925.

### Gel strength (`GelModel`, `GelState`)

Gel strength that builds up while the fluid rests and breaks down when it flows, after Bjørkevoll et al. (2003). It is the stress that the gel adds to the yield stress. `GelModel` holds the parameters, `GelState` the gel of one fluid element, for example a grid cell.

```csharp
// Gel readings at 10 s, 10 min and 30 min [Pa], less the stress of the broken fluid at the same speed
(double slope, double time) = GelModel.FitBuildUp(new[] { 10.0, 600.0, 1800.0 }, gelStrengths);
var gel = new GelModel(slope, time, fastFraction: 0.7, fastBreakTime: 10.0, slowBreakTime: 100.0); // break-down values of the mud

state = standsStill ? gel.Rest(state, dt) : gel.Flow(state, dt);
var law = new HerschelBulkleyLaw(yieldStress + gel.Strength(state), consistency, flowIndex);
```

- **Build-up:** C·ln(1 + t/tb), which is the logarithmic law of the paper after a short time and zero at the start. `FitBuildUp` takes two or more gel strengths.
- **Break-down:** a fast and a slow exponential in time, independent of the shear rate as measured from 3 to 10 1/s. The times and the fast fraction have no default. For the Laponite fluid of the paper the slow time was 1.7 min, the fast one at most about 10 s, and the fast part 60 to 85 % of the strength.
- **Interrupted rest or flow:** each part goes on along its own build-up curve from what it has left. This is an assumption of this package; the paper gives no law for it.
- **Temperature (optional):** a factor (T/Tref)^b on the strength, after Gandelman et al. (2007), who found nearly the same growth with time from 4 to 54 °C. b was −6.7 for their n-paraffin mud. It must be measured for each mud (`FitTemperatureExponent`), since clay muds can gel more when hot. The break-down times are taken as independent of temperature, which the paper did not test.
- **Pressure** is not included. Gandelman et al. found little influence, and no published law for it was found.

`Rest` and `Flow` are exact for any time step. The caller decides whether the fluid stands still. The logarithmic law should be checked against long rests when they matter: fitted to the gels after 30 and about 60 min of two bentonite muds (Ghofrani et al. 2000), it is 10 % low to 21 % high up to two days.

References: Bjørkevoll, Rommetveit, Aas, Gjeraldstveit and Merlo, SPE/IADC 79843 (2003); Gandelman et al., SPE/IADC 105881 (2007); Ghofrani, Bosch and Strahl, J. Can. Pet. Tech. 39 (2000) no. 5, 41.

## Building and testing

```powershell
dotnet build .\OSDC.DotnetLibraries.General\OSDC.DotnetLibraries.Drilling.Rheology\OSDC.DotnetLibraries.Drilling.Rheology.csproj
dotnet test .\OSDC.DotnetLibraries.General\OSDC.DotnetLibraries.Drilling.Rheology.UnitTest\OSDC.DotnetLibraries.Drilling.Rheology.UnitTest.csproj
```

`OSDC.DotnetLibraries.Drilling.RheologyDebug.csproj` references `General.Common` as a project, for stepping through from a consumer.

## Publishing

The `.github/workflows/generate-pack-push-rheology.yml` workflow is triggered by a
`rheology-v<version>` tag or manually. It publishes through NuGet trusted
publishing with a short-lived OIDC credential; no long-lived NuGet API key is
required.

Create a GitHub environment named `nuget`, then configure the NuGet.org trusted
publishing policy with these GitHub Actions values:

- Repository owner: `Open-Source-Drilling-Community`
- Repository: `DotNetLibraries`
- Workflow file: `generate-pack-push-rheology.yml`
- Environment: `nuget`

Restrict the policy scope to the package pattern
`OSDC.DotnetLibraries.Drilling.Rheology`. Enable publishing new package versions
and, for the first release of this package ID, publishing new packages. Set the
GitHub Actions repository variable or secret `NUGET_USER` to the NuGet.org
username that owns the trusted publishing policy; use the profile username, not
an email address.

## Dependencies

`OSDC.DotnetLibraries.General.Common` (`Numeric`: tolerant comparisons and the undefined-value convention).

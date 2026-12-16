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

`ConduitFriction.Evaluate(flowCurve, conduit, density, meanVelocity, roughness)` returns a `ConduitFlow`: pressure gradient, wall shear stress τw = (Dh/4)·dp/ds, regime, Reynolds number, n′ and the laminar gradient. Odd in velocity.

- Reynolds number: Metzner–Reed, Re = 8ρv²/τw (pipe) or 12ρv²/τw (slot), with τw the laminar wall stress, so that laminar flow gives λ = 64/Re or 96/Re.
- Regime limits: Guillot (1990), ReL = 3250 − 1150n′ and ReT = 4150 − 1150n′.
- Turbulent: Dodge–Metzner with Reed–Pilehvari roughness, 1/√f = −4·log10(0.27·ε/Dh + 10^(0.1/n′^1.2)·(Re·f^(1 − n′/2))^(−1/n′^0.75)), solved in x = 1/√f by a bracketed Newton iteration. n′ is raised to 0.2, the lower end of the Dodge–Metzner chart. For n′ ≥ 2, beyond the correlation, the laminar gradient is kept.
- Transition: L + w·max(0, T − L), with L the laminar gradient, T the turbulent gradient (λ at ReT inside the transition) and w = (Re − ReL)/(ReT − ReL). The result is never below the laminar gradient and continuous at both limits.
- `YieldPressureGradient`: 4τy/Dh, the gradient needed to start a yield-stress fluid from rest. Sticking at zero velocity is left to the caller.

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

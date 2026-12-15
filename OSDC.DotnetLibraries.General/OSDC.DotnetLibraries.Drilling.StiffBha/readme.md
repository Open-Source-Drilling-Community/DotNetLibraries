# OSDC.DotnetLibraries.Drilling.StiffBha

Static three-dimensional model of a stiff bottom hole assembly (BHA) in a hole, using beam-column finite elements and unilateral
contact with the hole wall. All quantities are SI.

## What it computes

For a string described from the bit upward (`BhaDescription`), a hole axis (`HoleDefinition`: survey stations, minimum curvature tangent,
constant gauge diameter) and operating data (`StiffBhaOptions`: bit measured depth, weight on bit, mud density, ...):

* lateral offset of the string axis from the hole axis (two components, in a frame transported along the hole, `e1` = high side at the bit),
* total bending moment `EI (k0 + u'')` in the two transverse planes,
* contact forces of stabilizer blades, wear bands and collar bodies against the wall,
* the reaction at the bit, i.e. the side force applied by the bit on the formation,
* the effective axial force profile, and 3D coordinates of the hole axis and of the string axis.

```csharp
var bha  = BhaDescription.FromFile("bha.json");
var hole = new HoleDefinition(stations, holeDiameter: 0.2159);
var res  = StiffBhaModel.Solve(bha, hole, new StiffBhaOptions { BitMeasuredDepth = 3000, WeightOnBit = 30e3, MudDensity = 1100 });
double[] moment = res.MomentMagnitude;   // N.m by node, from the bit upward
```

## Formulation

Offsets (u1, u2) from the hole axis in a parallel-transported frame; for each direction an Euler-Bernoulli Hermite element (offset and
slope per node, 4 degrees of freedom per node). Potential energy per length:

`1/2 EI |k0 + u''|^2 + 1/2 N |u'|^2 - N k0.u - q.u`

with `k0` the curvature vector of the hole axis, `N` the effective axial force (tension positive: `-WOB` at the bit, plus the component of
the submerged weight along the hole) and `q` the transverse component of the submerged weight. The hole wall is a polygon (16 sides by
default, tangent to the clearance circle) so that every contact constraint is linear; they are enforced with an augmented Lagrangian and an
active set updated at each iteration. Weight and weight on bit are ramped in `LoadSteps` steps. The bit is held on the hole axis (free to
rotate); the top of the modelled string is held on the axis (`TopBoundary.PinnedOnAxis`) or free.

## Limits (v0.1)

* small-offset linearisation: offsets must stay small compared with the radius of curvature of the hole (millimetres to centimetres);
* no friction, torque, shear deformation, dynamics, or geometric non-linearity of large rotations;
* contacts are at mesh nodes (nodes are placed at every contact ring and at component boundaries, maximum element length 0.5 m by default);
* constant hole diameter (no washout), no tool-joint upsets;
* the effective axial force comes from weight on bit and weight only (no drag).

## Tests

`OSDC.DotnetLibraries.Drilling.StiffBha.UnitTest` checks the element and solver against closed forms (simply supported beam under uniform
load, beam-column under compression and tension, straight chord in a circular arc), the contact behaviour (sag limited by the clearance,
vertical equilibrium) and global transverse equilibrium for an inclined hole with an anonymized BHA (`TestData/AnonymizedBhaA.json`).

## Possible next steps

Mass matrix and modal analysis (natural frequencies and mode shapes for lateral vibration), axial friction in the effective force,
comparison with the ORPHEE3D reference code, calibration against measured static bending moment.

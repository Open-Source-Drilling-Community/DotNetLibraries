# DotNetLibraries

This repository has been created and is maintained by the NORCE Energy Modelling & Simulation team. This research work has been funded by the [Research Council of Norway](https://www.forskningsradet.no/) and [Industry partners](https://www.digiwells.no/about/board/) in the framework of the center for research-based innovation [SFI Digiwells (2020-2028)](https://www.digiwells.no/) focused on Digitalization, Drilling Engineering and GeoSteering. Part of it is hereby donated **without any limit or warranty** to the Society of Petroleum (SPE) Open Source Drilling Community under the **MIT** license, a sub-committee of the Drilling System Automation Technical Section. Anyone is thus **free to use** the source code of this repository **under its own responsibility**.

## General description
It contains the following standard libraries implemented in .NET, relevant for the development of scientific applications:
- [APIProxy](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.General.APIProxy): generic http client features to handle REST API requests and responses
- [Common](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.General.Common): general purpose classes/interfaces to handle data and variables
- [DataManagement](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.General.DataManagement): utility classes to identify data
- [JsonSD](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.General.JsonSD): serialization program used to expose data in json format typically used for REST API payload
- [Math (unit tests)](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.General.Math.UnitTest): unit tests associated with the Math library
- [Math](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.General.Math): linear algebra utility classes and functions, including tolerance-aware enumeration and curvature-aware selection of constant-build-and-turn Cartesian target solutions
- [Octree](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.General.Octree): octree decomposition library
- [Octree (examples)](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.General.Octree.Example01): console app Octree management examples
- [Statistics](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.General.Statistics): general purpose statistical classes and functions
- [DrillingProperties](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.DrillingProperties): utility classes designed to handle uncertainty associated with scientific data
- [DrillingProperties (unit tests)](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.DrillingProperties.UnitTest): unit tests associated with the `DrillingProperty` library
- [DrillingProperties (Example 1)](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.DrillingProperties.Example01): An example of the primary use of `DrillingProperty` to describe uncertainty at the level of the properties of a class.
- [DrillingProperties (Example 2)](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.DrillingProperties.Example02): An example of use of `DrillingProperty` with a focus on the declation of meta data assocated with drilling properties using `Attribute`.
- [DrillingProperties (Example 3)](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.DrillingProperties.Example03): An example of use of `DrillingProperty` with a focus on the generation of the dictionary of descriptions of meta data associated with the drilling properies defined in an assembly.
- [Section](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.Section): directional-drilling section and multi-section well-path geometry. Constant-build-and-turn Cartesian targets can be constrained by peak curvature without discarding compliant alternative roots; curvature-only rejection retains the geometric root and has a distinct failure reason. Attitude-constrained double build-and-turn targets select the shortest exact pair, preventing low-rate multi-loop roots from displacing drilling-scale solutions. Failed `ComplexPath` calculations report the affected section and constraint, remaining unknowns, and residual or sensitivity information where available.
- [Surveying (unit tests)](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.Surveying.UnitTest): unit tests associated with the Surveying library
- [Surveying](https://github.com/Open-Source-Drilling-Community/DotNetLibraries/tree/main/OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.Surveying): utility classes and functions used in wellbore surveying

`UncertaintyEnvelope` normally calculates covariance from the supplied survey history. Callers that have already reconstructed complete multi-leg covariance can set `SurveyStationsPrepared`; the envelope then validates and consumes those matrices without rerunning a flattened instrument model.

## Deployment
Most of these libraries have been packaged as .NET NuGets and published to [nuget.org](https://www.nuget.org/packages?q=OSDC.Dotnetlibraries).

## Simplified transient drilling model

The [model and calibration library](OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel/readme.md) couples heat transfer, hydraulics, drill-string mechanics, bit-rock interaction, and cuttings transport. It includes steady, streaming, and shadow calibration. Its README covers the MIT-licensed .NET 8 package and the GitHub Actions workflow for nuget.org trusted publishing.

The [integration dashboard and digital-twin playback](OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest/README.md) exercise the library with anonymized drilling cases. The playback documentation explains the WOB and hook-load traces, calibration, and checkpoints. The [unit test project](OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest/README.md) covers the library's model and calibration behavior.

## Shared semantic catalogue

[Drilling.SemanticCatalogue](OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.SemanticCatalogue/README.md) source version 0.19.0 contains 643 concepts (640 Reviewed and three Deprecated legacy names). It adds cross-domain resource, evaluator, calculation-lifecycle, partition-transfer and execution-provenance vocabulary plus circular physical-envelope composition for positional uncertainty, while preserving the Unit Conversion, Trajectory and earlier provider vocabularies. It uses UnitConversion 3.4.5 and canonical drilling reference profile 1.1.0. Publication is a separate step.

## Shared resource classification

[General.ResourceClassification](OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.General.ResourceClassification/README.md)
provides common identity, feature and membership models and pure validation
helpers. Version 0.1.0 targets .NET 8 and references DataManagement 2.2.0.
Field and Cluster are the initial consumer migrations. The package README
documents ownership, contract preservation, validation policies and publication order.

## DrillingProperties publishing

DrillingProperties 10.2.12 references DWIS.API.DTO 2.2.35 in both the standard and debug projects. The RDF project references DWIS.Client.ReferenceImplementation 2.2.56.

The `generate-pack-push-drilling-properties.yml` workflow restores, builds, tests, packs and uploads the package artifact before publishing through `NuGet/login@v1` with GitHub OIDC. It requires `id-token: write` and a repository variable or secret named `NUGET_USER` containing the NuGet account username. No long-lived NuGet API key is used.

Configure a NuGet.org trusted publishing policy for owner `Open-Source-Drilling-Community`, repository `DotNetLibraries`, and workflow `generate-pack-push-drilling-properties.yml` (no environment). Run the workflow manually with the project version, or push a matching `drillingproperties-v<version>` tag. The requested version must match the project version. Verify the successful publishing run and NuGet.org indexing before consuming a release.
## Statistics dependency update
General.Statistics 3.3.6 depends on General.Math 1.4.2. Run the Statistics.UnitTest project
and dispatch generate-pack-push-statistics.yml with version 3.3.6 to publish.

## RigJobDescription dependency release

DrillingProperties 10.2.12 rebuilds against DWIS.API.DTO 2.2.35 (vocabulary 1.0.177), including the debug DTO reference. The RDF client reference is aligned to 2.2.56. Intended release consumers are Common.Model and the rig bridge; the inventory of other OSDC consumers was reviewed without an unrelated service-wide upgrade.

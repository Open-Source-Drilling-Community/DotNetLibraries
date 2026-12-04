# Simplified Transient Model unit tests

This .NET 8 NUnit project references the model and calibration library directly. It covers hydraulic geometry and transient flow, drill-string mechanics, bit-rock contact, heat transfer, cuttings transport, and steady and streaming calibration. Coupling tests cover the shared inlet fill tolerance, dry string loading, adaptive hydraulic-load predictor/corrector convergence, release of tensile bit contact, rollback of rejected steps, and atomic, isolated, deterministic simulation forks.

From the DotNetLibraries repository root, run the suite:

```powershell
dotnet test ./OSDC.DotnetLibraries.General/OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest/OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest.csproj -c Release
```

Add `--filter 'FullyQualifiedName~CouplingTests|FullyQualifiedName~CalibrationTests'` to focus on mechanical and hydraulic coupling, bit contact, and calibration. The field playback, chart calculations, and headless playback checks are documented in the [integration project README](../OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest/README.md).

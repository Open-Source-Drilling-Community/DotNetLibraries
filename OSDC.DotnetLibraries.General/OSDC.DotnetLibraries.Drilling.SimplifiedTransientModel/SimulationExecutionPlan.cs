namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public enum HeatTransferExecutionMode
    {
        FixedProfiles,
        Transient
    }

    public enum BitRockExecutionMode
    {
        Disabled,
        Mse,
        DetournayStribeck
    }

    /// <summary>
    /// Effective subsystem and fidelity selection derived from an immutable simulation specification.
    /// </summary>
    public sealed record SimulationExecutionPlan(
        MechanicalDynamicsMode Mechanics,
        HydraulicDynamicsMode Hydraulics,
        CuttingsTransportMode Cuttings,
        HeatTransferExecutionMode HeatTransfer,
        BitRockExecutionMode BitRock,
        bool SubBitGelPressureEnabled,
        bool FloatValveEnabled,
        bool FullWellGelEnabled = false,
        bool MudPropertyVariationEnabled = false,
        bool LedgeIncidentEnabled = false,
        bool AnnularPackOffEnabled = false,
        bool BedObstructionEnabled = false,
        bool BoreholeWashoutEnabled = false,
        bool BoreholeCollapseEnabled = false)
    {
        public static SimulationExecutionPlan FromSpecification(SimulationSpecification specification)
        {
            ArgumentNullException.ThrowIfNull(specification);
            return new SimulationExecutionPlan(
                specification.Mechanics.DynamicsMode,
                specification.Hydraulics.DynamicsMode,
                specification.Cuttings?.TransportMode ?? CuttingsTransportMode.NoCuttings,
                specification.HeatTransfer == null
                    ? HeatTransferExecutionMode.FixedProfiles
                    : HeatTransferExecutionMode.Transient,
                specification.ConfiguredBitRockModelKind switch
                {
                    BitRockModelKind.Mse => BitRockExecutionMode.Mse,
                    BitRockModelKind.DetournayStribeck => BitRockExecutionMode.DetournayStribeck,
                    _ => BitRockExecutionMode.Disabled
                },
                specification.Hydraulics.SubBitGelPressure != null,
                specification.FloatValve != null,
                specification.Hydraulics.FullWellGel != null,
                specification.MudPropertyVariation != null,
                specification.LedgeIncident != null,
                specification.Cuttings?.PackOff != null,
                specification.Cuttings?.BedObstruction != null,
                specification.BoreholeWashout != null,
                specification.BoreholeCollapse != null);
        }

        public ValidationResult ValidateCompatibility()
        {
            ValidationResult result = new();
            if (Hydraulics == HydraulicDynamicsMode.Disabled && Cuttings == CuttingsTransportMode.Transient)
            {
                result.AddError(
                    "EXECUTION_DISABLED_HYDRAULICS_TRANSIENT_CUTTINGS",
                    "Transient cuttings transport cannot be combined with disabled hydraulics because evolving bed and suspension states would diverge from the frozen hydraulic geometry. Select steady cuttings or no cuttings.");
            }
            if (Hydraulics == HydraulicDynamicsMode.Disabled && HeatTransfer == HeatTransferExecutionMode.Transient)
            {
                result.AddWarning(
                    "EXECUTION_DISABLED_HYDRAULICS_TRANSIENT_HEAT",
                    "Transient heat transfer uses frozen hydraulic density and flow fields while hydraulics is disabled; temperature does not feed back into pressure or density.");
            }
            if (Hydraulics == HydraulicDynamicsMode.Disabled && BitRock != BitRockExecutionMode.Disabled)
            {
                result.AddWarning(
                    "EXECUTION_DISABLED_HYDRAULICS_FIXED_DOMAIN",
                    "Bit-rock and mechanical calculations use the frozen hydraulic field and hydraulic domain while hydraulics is disabled.");
            }
            if (Mechanics == MechanicalDynamicsMode.Disabled && BitRock != BitRockExecutionMode.Disabled)
            {
                result.AddWarning(
                    "EXECUTION_DISABLED_MECHANICS_BIT_ROCK",
                    "The configured bit-rock state remains frozen while mechanics is disabled.");
            }
            if (LedgeIncidentEnabled && Mechanics != MechanicalDynamicsMode.Transient)
            {
                result.AddError(
                    "LEDGE_REQUIRES_TRANSIENT_MECHANICS",
                    "A ledge incident requires transient mechanical dynamics.");
            }
            if (AnnularPackOffEnabled &&
                (Hydraulics != HydraulicDynamicsMode.Transient || Cuttings != CuttingsTransportMode.Transient))
            {
                result.AddError(
                    "PACK_OFF_TRANSIENT_COUPLING_REQUIRED",
                    "Annular pack-off requires transient hydraulics and transient cuttings transport.");
            }
            if (BedObstructionEnabled &&
                (Mechanics != MechanicalDynamicsMode.Transient ||
                 Hydraulics != HydraulicDynamicsMode.Transient ||
                 Cuttings != CuttingsTransportMode.Transient))
            {
                result.AddError(
                    "BED_OBSTRUCTION_TRANSIENT_COUPLING_REQUIRED",
                    "High-inclination bed obstruction requires transient mechanics, hydraulics, and cuttings transport.");
            }
            if (BoreholeWashoutEnabled &&
                (Hydraulics != HydraulicDynamicsMode.Transient ||
                 Cuttings != CuttingsTransportMode.Transient))
            {
                result.AddError(
                    "WASHOUT_TRANSIENT_COUPLING_REQUIRED",
                    "Borehole washout requires transient hydraulics and transient cuttings transport.");
            }
            if (BoreholeCollapseEnabled &&
                (Mechanics != MechanicalDynamicsMode.Transient ||
                 Hydraulics != HydraulicDynamicsMode.Transient ||
                 Cuttings != CuttingsTransportMode.Transient))
            {
                result.AddError(
                    "COLLAPSE_TRANSIENT_COUPLING_REQUIRED",
                    "Borehole collapse requires transient mechanics, hydraulics, and cuttings transport.");
            }
            if (Hydraulics == HydraulicDynamicsMode.Disabled && SubBitGelPressureEnabled)
            {
                result.AddWarning(
                    "EXECUTION_DISABLED_HYDRAULICS_SUB_BIT_GEL",
                    "The configured sub-bit gel-pressure state remains frozen while hydraulics is disabled.");
            }
            if (Hydraulics == HydraulicDynamicsMode.SteadyState && SubBitGelPressureEnabled)
            {
                result.AddError(
                    "HYDRAULIC_STEADY_SUB_BIT_GEL",
                    "Steady hydraulics cannot be combined with the transient sub-bit gel-pressure model.");
            }
            if (Hydraulics != HydraulicDynamicsMode.Transient && FullWellGelEnabled)
            {
                result.AddError(
                    "FULL_WELL_GEL_TRANSIENT_REQUIRED",
                    "Full-well gel evolution requires transient hydraulics.");
            }
            return result;
        }
    }
}

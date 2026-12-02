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
        bool MudPropertyVariationEnabled = false)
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
                specification.MudPropertyVariation != null);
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

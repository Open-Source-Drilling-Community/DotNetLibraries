namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public enum InternalFillConfirmationMode
    {
        ModelPredicted,
        AwaitingPressureConfirmation,
        PressureConfirmed
    }

    /// <summary>
    /// Transient hydraulic boundary conditions and local wall fields. SI units are m3/s, Pa, m/s, rad/s, and m2.
    /// </summary>
    public sealed record HydraulicTransientInputs(
        double InletVolumetricFlowRate,
        double AnnularOutletPressure,
        IReadOnlyList<double>? PipeAxialVelocity = null,
        IReadOnlyList<double>? PipeAngularVelocity = null,
        IReadOnlyList<double>? DepositedBedArea = null,
        IReadOnlyList<double>? SuspendedVolumeFraction = null,
        IReadOnlyList<double>? PipeEccentricity = null,
        double? CurrentBitDepth = null,
        double? CurrentBottomHoleDepth = null,
        double? BitAxialVelocity = null,
        bool? AnnulusAutoFill = null,
        double? PassiveInletSupplyPressure = null,
        MudPropertyCorrection? InletMudPropertyCorrection = null,
        double? InletFluidTemperature = null,
        InternalFillConfirmationMode InternalFillConfirmation = InternalFillConfirmationMode.ModelPredicted,
        IReadOnlyList<double>? PackedCuttingsAreaFraction = null,
        IReadOnlyList<double>? BedObstructionAreaFraction = null);

    public sealed record HydraulicTransientSnapshot(
        double Time,
        IReadOnlyList<double> CellMeasuredDepth,
        IReadOnlyList<double> InternalCellPressure,
        IReadOnlyList<double> AnnularCellPressure,
        IReadOnlyList<double> InternalCellDensity,
        IReadOnlyList<double> AnnularCellDensity,
        IReadOnlyList<double> InternalFaceFlow,
        IReadOnlyList<double> AnnularFaceFlow,
        IReadOnlyList<double> OpenAnnularArea,
        double InletPressure,
        double InternalPressureAboveBit,
        double AnnularPressureAboveBit,
        double BitPressureDrop,
        double TotalFluidMass,
        double CumulativeBoundaryMass,
        double MassResidual,
        double ActiveLength = double.NaN,
        IReadOnlyList<double>? AnnularMixtureDensity = null,
        IReadOnlyList<double>? SuspendedVolumeFraction = null,
        IReadOnlyList<double>? SubBitCellMeasuredDepth = null,
        IReadOnlyList<double>? SubBitCellPressure = null,
        IReadOnlyList<double>? SubBitGelStrength = null,
        double PressureBelowBit = double.NaN,
        double BottomHolePressure = double.NaN,
        double SubBitExchangeFlowRate = 0.0,
        bool? FloatValveOpen = null,
        double FloatValvePressureAbove = double.NaN,
        double FloatValvePressureBelow = double.NaN,
        double FloatValveFlowRate = double.NaN,
        IReadOnlyList<double>? InternalCellTemperature = null,
        IReadOnlyList<double>? PipeCellTemperature = null,
        IReadOnlyList<double>? AnnularCellTemperature = null,
        double InternalLiquidLevelDepth = 0.0,
        double AnnularLiquidLevelDepth = 0.0,
        double InternalLiquidVolume = double.NaN,
        double AnnularLiquidVolume = double.NaN,
        bool AnnulusAutoFillEnabled = true,
        double CumulativeAnnularAutoFillVolume = 0.0,
        IReadOnlyList<double>? InternalPvtBlend = null,
        IReadOnlyList<double>? AnnularPvtBlend = null,
        IReadOnlyList<double>? InternalGelStrength = null,
        IReadOnlyList<double>? AnnularGelStrength = null,
        InternalFillConfirmationMode InternalFillConfirmation = InternalFillConfirmationMode.ModelPredicted,
        double UnresolvedInternalFillVolume = 0.0,
        double CumulativeInternalFillCorrectionVolume = 0.0,
        double AppliedInletFlowRate = double.NaN,
        IReadOnlyList<double>? PackedCuttingsAreaFraction = null,
        IReadOnlyList<double>? BedObstructionAreaFraction = null,
        IReadOnlyList<double>? InternalFrictionGradient = null,
        IReadOnlyList<double>? AnnularFrictionGradient = null);

    public sealed record HydraulicTransientStepResult(
        HydraulicTransientSnapshot Snapshot,
        ValidationResult Validation,
        int Substeps)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    public sealed record HydraulicDomainRemapResult(
        HydraulicTransientSnapshot Snapshot,
        ValidationResult Validation)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    /// <summary>
    /// Conservative staggered finite-volume transient hydraulics. Cell mass is conserved and face flow
    /// is advanced from pressure, gravity, wall loss, and the bit restriction.
    /// </summary>
    public sealed class HydraulicTransientSystem
    {
        private SimulationSpecification specification_;
        private HydraulicGeometry geometry_;
        private double[] internalMass_;
        private double[] annularMass_;
        private double[] internalPressure_;
        private double[] annularPressure_;
        private double[] internalDensity_;
        private double[] annularDensity_;
        private double[] annularMixtureDensity_;
        private double[] suspendedVolumeFraction_;
        private double[] internalFlow_;
        private double[] annularFlow_;
        private double[] openAnnularArea_;
        private double[] bedArea_;
        private double[] packedCuttingsAreaFraction_;
        private double[] bedObstructionAreaFraction_;
        // Signed wall-friction pressure gradient (Pa/m, positive for flow toward the bit) that the last
        // accepted momentum update applied in each cell; the string's wall shear load is built from it.
        private double[] internalFrictionGradient_;
        private double[] annularFrictionGradient_;
        private double[][] internalMudCoordinateMass_;
        private double[][] annularMudCoordinateMass_;
        private double[] internalGelAge_;
        private double[] annularGelAge_;
        private double[] internalFastGel_;
        private double[] internalSlowGel_;
        private double[] annularFastGel_;
        private double[] annularSlowGel_;
        private double time_;
        private double initialMass_;
        private double cumulativeBoundaryMass_;
        private double inletPressure_;
        private double internalBitPressure_;
        private double annularBitPressure_;
        private readonly SubBitGelPressureSystem? subBitGelPressure_;
        private bool? floatValveOpen_;
        private double floatValvePressureAbove_ = double.NaN;
        private double floatValvePressureBelow_ = double.NaN;
        private double floatValveFlowRate_ = double.NaN;
        private readonly TransientHeatTransferSystem? heatTransfer_;
        private LiquidLevelTrackingOptions liquidLevelOptions_;
        private double trackedInternalLiquidMass_;
        private double trackedAnnularLiquidMass_;
        private double internalLiquidLevelDepth_;
        private double annularLiquidLevelDepth_;
        private double internalLiquidVolume_;
        private double annularLiquidVolume_;
        private bool annulusAutoFillEnabled_;
        private double cumulativeAnnularAutoFillVolume_;
        private InternalFillConfirmationMode internalFillConfirmation_;
        private double unresolvedInternalFillVolume_;
        private double cumulativeInternalFillCorrectionVolume_;
        private double appliedInletFlowRate_;

        public HydraulicTransientSystem(
            SimulationSpecification specification,
            HydraulicGeometry geometry,
            HydraulicSteadySnapshot initialState,
            IReadOnlyList<double>? depositedBedArea = null)
        {
            specification_ = specification ?? throw new ArgumentNullException(nameof(specification));
            geometry_ = geometry ?? throw new ArgumentNullException(nameof(geometry));
            ArgumentNullException.ThrowIfNull(initialState);
            int count = geometry.Cells.Count;
            if (initialState.InternalFacePressure.Count != count + 1 ||
                initialState.AnnularFacePressure.Count != count + 1 ||
                initialState.OpenAnnularArea.Count != count)
            {
                throw new ArgumentException("The steady state does not match the hydraulic geometry.", nameof(initialState));
            }
            if (depositedBedArea != null && depositedBedArea.Count != count)
            {
                throw new ArgumentException($"Deposited bed area must contain {count} values.", nameof(depositedBedArea));
            }

            bedArea_ = depositedBedArea?.ToArray() ?? new double[count];
            packedCuttingsAreaFraction_ = new double[count];
            bedObstructionAreaFraction_ = new double[count];
            internalFrictionGradient_ = initialState.InternalFrictionGradient.ToArray();
            annularFrictionGradient_ = initialState.AnnularFrictionGradient.ToArray();
            openAnnularArea_ = initialState.OpenAnnularArea.ToArray();
            internalPressure_ = new double[count];
            annularPressure_ = new double[count];
            internalDensity_ = new double[count];
            annularDensity_ = new double[count];
            annularMixtureDensity_ = new double[count];
            suspendedVolumeFraction_ = new double[count];
            internalMass_ = new double[count];
            annularMass_ = new double[count];
            internalMudCoordinateMass_ = CreateCoordinateMass(count);
            annularMudCoordinateMass_ = CreateCoordinateMass(count);
            internalGelAge_ = new double[count];
            annularGelAge_ = new double[count];
            internalFastGel_ = new double[count];
            internalSlowGel_ = new double[count];
            annularFastGel_ = new double[count];
            annularSlowGel_ = new double[count];
            for (int index = 0; index < count; index++)
            {
                HydraulicCellGeometry cell = geometry.Cells[index];
                internalPressure_[index] = 0.5 * (initialState.InternalFacePressure[index] + initialState.InternalFacePressure[index + 1]);
                annularPressure_[index] = 0.5 * (initialState.AnnularFacePressure[index] + initialState.AnnularFacePressure[index + 1]);
                internalDensity_[index] = specification.Pvt.Density(internalPressure_[index], cell.InternalTemperature);
                annularDensity_[index] = specification.Pvt.Density(annularPressure_[index], cell.AnnularTemperature);
                annularMixtureDensity_[index] = annularDensity_[index];
                internalMass_[index] = internalDensity_[index] * cell.InternalArea * cell.Length;
                annularMass_[index] = annularDensity_[index] * openAnnularArea_[index] * cell.Length;
            }
            internalFlow_ = Enumerable.Repeat(initialState.VolumetricFlowRate, count + 1).ToArray();
            annularFlow_ = Enumerable.Repeat(-initialState.VolumetricFlowRate, count + 1).ToArray();
            appliedInletFlowRate_ = initialState.VolumetricFlowRate;
            inletPressure_ = initialState.InletPressure;
            internalBitPressure_ = initialState.InternalPressureAboveBit;
            annularBitPressure_ = initialState.AnnularPressureAboveBit;
            if (specification.FloatValve is FloatValveSpecification initialFloatValve)
            {
                FloatValveResult valve = FloatValve.Apply(
                    internalBitPressure_, annularBitPressure_, initialFloatValve.PressureTolerance,
                    initialState.VolumetricFlowRate);
                floatValveOpen_ = valve.IsOpen;
                floatValvePressureAbove_ = valve.PressureAbove;
                floatValvePressureBelow_ = valve.PressureBelow;
                floatValveFlowRate_ = valve.VolumetricFlowRate;
            }
            if (specification.Hydraulics.SubBitGelPressure != null)
            {
                subBitGelPressure_ = new SubBitGelPressureSystem(specification.Hydraulics.SubBitGelPressure);
            }
            if (specification.HeatTransfer != null)
            {
                heatTransfer_ = new TransientHeatTransferSystem(specification.HeatTransfer, geometry);
            }
            liquidLevelOptions_ = specification.Hydraulics.LiquidLevels ?? new LiquidLevelTrackingOptions();
            annulusAutoFillEnabled_ = liquidLevelOptions_.AnnulusAutoFill;
            trackedInternalLiquidMass_ = MassBelowLevel(
                liquidLevelOptions_.InitialInternalLiquidLevelDepth, isInternal: true);
            trackedAnnularLiquidMass_ = MassBelowLevel(
                liquidLevelOptions_.InitialAnnularLiquidLevelDepth, isInternal: false);
            RefreshLiquidLevels(annulusAutoFillEnabled_, countAutoFill: false);
            initialMass_ = TotalMass();
        }

        public double Time => time_;

        public HydraulicTransientSnapshot GetSnapshot() => CreateSnapshot();

        /// <summary>
        /// Starts a new accounting interval at time zero while preserving the complete hydraulic and thermal state.
        /// </summary>
        public void RebaseTime()
        {
            time_ = 0.0;
            initialMass_ = TotalMass();
            cumulativeBoundaryMass_ = 0.0;
            cumulativeAnnularAutoFillVolume_ = 0.0;
            unresolvedInternalFillVolume_ = 0.0;
            cumulativeInternalFillCorrectionVolume_ = 0.0;
        }

        /// <summary>
        /// Updates the physical internal-string inlet after a stopped string-length change while
        /// conserving the accepted internal and annular liquid inventories. Added pipe above RTE
        /// therefore starts empty; the annular free surface remains bounded by RTE.
        /// </summary>
        internal void ReconfigureStringTop(SimulationSpecification specification)
        {
            ArgumentNullException.ThrowIfNull(specification);
            specification_ = specification;
            liquidLevelOptions_ = specification.Hydraulics.LiquidLevels ?? new LiquidLevelTrackingOptions();
            RefreshLiquidLevels(annulusAutoFillEnabled_, countAutoFill: false);
            if (!InternalLiquidColumnIsFull())
            {
                inletPressure_ = liquidLevelOptions_.FreeSurfacePressure;
                Array.Fill(internalFlow_, 0.0);
                appliedInletFlowRate_ = 0.0;
            }
        }

        /// <summary>
        /// Moves the hydraulic state to a rebuilt active domain while preserving the accepted density/PVT
        /// field. Fluid introduced or removed by the moving boundary is included in boundary-mass accounting.
        /// </summary>
        public HydraulicDomainRemapResult RemapDomain(
            HydraulicGeometry newGeometry,
            IReadOnlyList<double>? remappedBedArea = null,
            IReadOnlyList<double>? remappedSuspendedVolumeFraction = null,
            IReadOnlyList<double>? remappedPackedCuttingsAreaFraction = null,
            IReadOnlyList<double>? remappedBedObstructionAreaFraction = null,
            bool preserveExistingFluidMass = false)
        {
            ArgumentNullException.ThrowIfNull(newGeometry);
            ValidationResult validation = new();
            if (newGeometry.Cells.Count == 0 || newGeometry.Cells.Any(cell =>
                !ValidationNumbers.IsFinite(cell.Length) || cell.Length <= 0.0))
            {
                validation.AddError("HYDRAULIC_DOMAIN_GEOMETRY", "The replacement hydraulic domain must contain positive finite cells.");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            if (bedArea_.Any(area => area > 0.0) && remappedBedArea == null)
            {
                validation.AddError("HYDRAULIC_DOMAIN_BED_REMAP_REQUIRED", "A conservatively remapped deposited-bed field is required when the hydraulic domain contains a bed.");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            if (suspendedVolumeFraction_.Any(value => value > 0.0) && remappedSuspendedVolumeFraction == null)
            {
                validation.AddError("HYDRAULIC_DOMAIN_SUSPENSION_REMAP_REQUIRED", "A conservatively remapped suspended-cuttings field is required when the hydraulic domain contains suspended solids.");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            if (packedCuttingsAreaFraction_.Any(value => value > 0.0) && remappedPackedCuttingsAreaFraction == null)
            {
                validation.AddError("HYDRAULIC_DOMAIN_PACK_REMAP_REQUIRED",
                    "A remapped packed-cuttings field is required when the hydraulic domain contains a pack-off.");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            if (bedObstructionAreaFraction_.Any(value => value > 0.0) &&
                remappedBedObstructionAreaFraction == null)
            {
                validation.AddError("HYDRAULIC_DOMAIN_BED_OBSTRUCTION_REMAP_REQUIRED",
                    "A remapped bed-obstruction field is required when the hydraulic domain contains a compacted bed.");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }

            int count = newGeometry.Cells.Count;
            if (preserveExistingFluidMass &&
                (count != geometry_.Cells.Count || newGeometry.Cells.Select((cell, index) =>
                    System.Math.Abs(cell.StartMeasuredDepth - geometry_.Cells[index].StartMeasuredDepth) > 1.0e-9 ||
                    System.Math.Abs(cell.EndMeasuredDepth - geometry_.Cells[index].EndMeasuredDepth) > 1.0e-9).Any(changed => changed)))
            {
                validation.AddError("HYDRAULIC_DOMAIN_MASS_PRESERVATION_TOPOLOGY",
                    "Preserving the existing fluid mass requires an unchanged hydraulic cell topology.");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            if (remappedBedArea != null && remappedBedArea.Count != count)
            {
                validation.AddError("HYDRAULIC_DOMAIN_BED_SHAPE", $"Remapped deposited-bed area must contain {count} values.");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            if (remappedSuspendedVolumeFraction != null &&
                (remappedSuspendedVolumeFraction.Count != count || remappedSuspendedVolumeFraction.Any(value =>
                    !ValidationNumbers.IsFinite(value) || value < 0.0 || value > 1.0)))
            {
                validation.AddError("HYDRAULIC_DOMAIN_SUSPENSION_SHAPE", $"Remapped suspended-cuttings volume fraction must contain {count} finite values in [0, 1].");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            if (remappedPackedCuttingsAreaFraction != null &&
                (remappedPackedCuttingsAreaFraction.Count != count || remappedPackedCuttingsAreaFraction.Any(value =>
                    !ValidationNumbers.IsFinite(value) || value < 0.0 || value > 1.0)))
            {
                validation.AddError("HYDRAULIC_DOMAIN_PACK_SHAPE",
                    $"Remapped packed-cuttings area fraction must contain {count} finite values in [0, 1].");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            if (remappedBedObstructionAreaFraction != null &&
                (remappedBedObstructionAreaFraction.Count != count ||
                 remappedBedObstructionAreaFraction.Any(value =>
                    !ValidationNumbers.IsFinite(value) || value < 0.0 || value > 1.0)))
            {
                validation.AddError("HYDRAULIC_DOMAIN_BED_OBSTRUCTION_SHAPE",
                    $"Remapped bed-obstruction area fraction must contain {count} finite values in [0, 1].");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            if (specification_.Cuttings == null &&
                remappedSuspendedVolumeFraction?.Any(value => value > 0.0) == true)
            {
                validation.AddError("HYDRAULIC_SUSPENDED_SPECIFICATION", "A cuttings specification is required for nonzero suspended-solids volume fraction.");
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            double[] newBedArea = remappedBedArea?.ToArray() ?? new double[count];
            double[] newSuspendedVolumeFraction = remappedSuspendedVolumeFraction?.ToArray() ?? new double[count];
            double[] newPackedCuttingsAreaFraction = remappedPackedCuttingsAreaFraction?.ToArray() ?? new double[count];
            double[] newBedObstructionAreaFraction = remappedBedObstructionAreaFraction?.ToArray() ?? new double[count];
            double[] newOpenArea = new double[count];
            for (int index = 0; index < count; index++)
            {
                EquivalentAnnulusResult annulus = EquivalentAnnulus.Calculate(
                    newGeometry.Cells[index].GeometricAnnularArea,
                    newGeometry.Cells[index].DrillStringOutsideDiameter,
                    newBedArea[index],
                    specification_.Hydraulics.MinimumOpenAnnularAreaFraction);
                validation.Merge(annulus.Validation);
                if (!annulus.IsSuccess)
                {
                    return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
                }
                newOpenArea[index] = annulus.OpenArea;
            }

            Checkpoint checkpoint = CaptureCheckpoint();
            HydraulicGeometry oldGeometry = geometry_;
            bool internalColumnWasFull = InternalLiquidColumnIsFull();
            double oldMass = TotalMass();
            double oldEnd = oldGeometry.Cells[^1].EndMeasuredDepth;

            double[] newInternalMass = preserveExistingFluidMass
                ? (double[])internalMass_.Clone()
                : new double[count];
            double[] newAnnularMass = preserveExistingFluidMass
                ? (double[])annularMass_.Clone()
                : new double[count];
            if (!preserveExistingFluidMass)
            {
                for (int index = 0; index < count; index++)
                {
                    HydraulicCellGeometry cell = newGeometry.Cells[index];
                    double internalDensityLength = IntegrateRemappedDensity(
                        oldGeometry, internalDensity_, cell.StartMeasuredDepth, cell.EndMeasuredDepth, oldEnd);
                    double annularDensityLength = IntegrateRemappedDensity(
                        oldGeometry, annularDensity_, cell.StartMeasuredDepth, cell.EndMeasuredDepth, oldEnd);
                    newInternalMass[index] = cell.InternalArea * internalDensityLength;
                    newAnnularMass[index] = newOpenArea[index] * annularDensityLength;
                }
            }

            double[] newInternalFlow = InterpolateFaceField(oldGeometry, internalFlow_, newGeometry);
            double[] newAnnularFlow = InterpolateFaceField(oldGeometry, annularFlow_, newGeometry);
            double[][] newInternalMudCoordinates = preserveExistingFluidMass
                ? internalMudCoordinateMass_.Select(values => (double[])values.Clone()).ToArray()
                : CreateCoordinateMass(count);
            double[][] newAnnularMudCoordinates = preserveExistingFluidMass
                ? annularMudCoordinateMass_.Select(values => (double[])values.Clone()).ToArray()
                : CreateCoordinateMass(count);
            if (!preserveExistingFluidMass)
            {
                for (int coordinate = 0; coordinate < 4; coordinate++)
                {
                    double[] oldInternalCoordinate = Enumerable.Range(0, oldGeometry.Cells.Count)
                        .Select(index => internalMudCoordinateMass_[coordinate][index] / internalMass_[index]).ToArray();
                    double[] oldAnnularCoordinate = Enumerable.Range(0, oldGeometry.Cells.Count)
                        .Select(index => annularMudCoordinateMass_[coordinate][index] / annularMass_[index]).ToArray();
                    double[] remappedInternal = InterpolateCellField(oldGeometry, oldInternalCoordinate, newGeometry);
                    double[] remappedAnnular = InterpolateCellField(oldGeometry, oldAnnularCoordinate, newGeometry);
                    for (int index = 0; index < count; index++)
                    {
                        newInternalMudCoordinates[coordinate][index] = remappedInternal[index] * newInternalMass[index];
                        newAnnularMudCoordinates[coordinate][index] = remappedAnnular[index] * newAnnularMass[index];
                    }
                }
            }
            double[] newInternalGelAge = preserveExistingFluidMass ? (double[])internalGelAge_.Clone() :
                InterpolateCellField(oldGeometry, internalGelAge_, newGeometry);
            double[] newAnnularGelAge = preserveExistingFluidMass ? (double[])annularGelAge_.Clone() :
                InterpolateCellField(oldGeometry, annularGelAge_, newGeometry);
            double[] newInternalFastGel = preserveExistingFluidMass ? (double[])internalFastGel_.Clone() :
                InterpolateCellField(oldGeometry, internalFastGel_, newGeometry);
            double[] newInternalSlowGel = preserveExistingFluidMass ? (double[])internalSlowGel_.Clone() :
                InterpolateCellField(oldGeometry, internalSlowGel_, newGeometry);
            double[] newAnnularFastGel = preserveExistingFluidMass ? (double[])annularFastGel_.Clone() :
                InterpolateCellField(oldGeometry, annularFastGel_, newGeometry);
            double[] newAnnularSlowGel = preserveExistingFluidMass ? (double[])annularSlowGel_.Clone() :
                InterpolateCellField(oldGeometry, annularSlowGel_, newGeometry);
            heatTransfer_?.Remap(oldGeometry, newGeometry);
            geometry_ = newGeometry;
            internalMass_ = newInternalMass;
            annularMass_ = newAnnularMass;
            internalMudCoordinateMass_ = newInternalMudCoordinates;
            annularMudCoordinateMass_ = newAnnularMudCoordinates;
            internalGelAge_ = newInternalGelAge;
            annularGelAge_ = newAnnularGelAge;
            internalFastGel_ = newInternalFastGel;
            internalSlowGel_ = newInternalSlowGel;
            annularFastGel_ = newAnnularFastGel;
            annularSlowGel_ = newAnnularSlowGel;
            internalPressure_ = new double[count];
            annularPressure_ = new double[count];
            internalDensity_ = new double[count];
            annularDensity_ = new double[count];
            annularMixtureDensity_ = new double[count];
            suspendedVolumeFraction_ = newSuspendedVolumeFraction;
            packedCuttingsAreaFraction_ = newPackedCuttingsAreaFraction;
            bedObstructionAreaFraction_ = newBedObstructionAreaFraction;
            internalFrictionGradient_ = InterpolateCellField(oldGeometry, internalFrictionGradient_, newGeometry);
            annularFrictionGradient_ = InterpolateCellField(oldGeometry, annularFrictionGradient_, newGeometry);
            internalFlow_ = newInternalFlow;
            annularFlow_ = newAnnularFlow;
            openAnnularArea_ = newOpenArea;
            bedArea_ = newBedArea;

            double massDifference = TotalMass() - oldMass;
            if (!preserveExistingFluidMass)
            {
                cumulativeBoundaryMass_ += massDifference;
            }
            if (!UpdatePropertiesFromMass(validation))
            {
                Restore(checkpoint);
                return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
            }
            // A domain rebuild redistributes the accepted full-column mass over a different
            // grid. Keep the separate liquid-inventory tracker consistent with that remapped
            // state; otherwise the next positive-flow step briefly enters partial-fill mode,
            // reporting zero through-flow and atmospheric inlet pressure.
            if (internalColumnWasFull)
            {
                trackedInternalLiquidMass_ = MassBelowLevel(InternalTopDepth(), isInternal: true);
            }
            RefreshLiquidLevels(annulusAutoFillEnabled_, countAutoFill: true);
            // Boundary pressures are face quantities. Preserve their accepted pre-remap values;
            // replacing them by new cell-centre pressures creates a half-cell pressure jump that
            // periodically excites the coupled mechanical system during drilling.
            return new HydraulicDomainRemapResult(CreateSnapshot(), validation);
        }

        internal object CaptureState() => CaptureCheckpoint();

        internal ValidationResult ApplySpecification(SimulationSpecification specification)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ValidationResult validation = specification.Hydraulics.Validate();
            if (specification.Hydraulics.DynamicsMode != specification_.Hydraulics.DynamicsMode)
            {
                validation.AddError("CALIBRATION_HYDRAULIC_MODE",
                    "Applying a calibration cannot change the hydraulic execution mode.");
            }
            if ((specification.Hydraulics.SubBitGelPressure == null) !=
                (specification_.Hydraulics.SubBitGelPressure == null))
            {
                validation.AddError("CALIBRATION_SUB_BIT_MODEL",
                    "Applying a calibration cannot enable or disable the separately allocated sub-bit model.");
            }
            if (validation.IsValid)
            {
                if (specification_.Hydraulics.FullWellGel != null &&
                    specification.Hydraulics.FullWellGel == null)
                {
                    Array.Clear(internalGelAge_);
                    Array.Clear(annularGelAge_);
                    Array.Clear(internalFastGel_);
                    Array.Clear(internalSlowGel_);
                    Array.Clear(annularFastGel_);
                    Array.Clear(annularSlowGel_);
                }
                specification_ = specification;
            }
            return validation;
        }

        internal void RestoreState(object state)
        {
            if (state is not Checkpoint checkpoint)
            {
                throw new ArgumentException("State checkpoint belongs to a different solver.", nameof(state));
            }
            Restore(checkpoint);
        }

        internal void RestoreProjectedState(object state, HydraulicGeometry geometry, bool useReferenceMud)
        {
            var checkpoint = (Checkpoint)state;
            Restore(checkpoint with { Geometry = geometry });
            if (!useReferenceMud) return;

            // The steady solver uses the calibrated reference mud. Evaluate its PVT
            // at the accepted pressures and temperatures before any remap or step.
            double oldMass = TotalMass();
            int count = geometry.Cells.Count;
            internalDensity_ = new double[count];
            annularDensity_ = new double[count];
            internalMass_ = new double[count];
            annularMass_ = new double[count];
            annularMixtureDensity_ = new double[count];
            internalMudCoordinateMass_ = CreateCoordinateMass(count);
            annularMudCoordinateMass_ = CreateCoordinateMass(count);
            for (int index = 0; index < count; index++)
            {
                HydraulicCellGeometry cell = geometry.Cells[index];
                internalDensity_[index] = specification_.Pvt.Density(internalPressure_[index], InternalTemperature(index));
                annularDensity_[index] = specification_.Pvt.Density(annularPressure_[index], AnnularTemperature(index));
                internalMass_[index] = internalDensity_[index] * cell.InternalArea * cell.Length;
                annularMass_[index] = annularDensity_[index] * openAnnularArea_[index] * cell.Length;
            }
            cumulativeBoundaryMass_ += TotalMass() - oldMass;
            trackedInternalLiquidMass_ = MassBelowLevel(internalLiquidLevelDepth_, isInternal: true);
            trackedAnnularLiquidMass_ = MassBelowLevel(annularLiquidLevelDepth_, isInternal: false);
            UpdateMixtureDensity();
        }

        public HydraulicTransientStepResult Advance(double timeStep, HydraulicTransientInputs inputs)
        {
            ArgumentNullException.ThrowIfNull(inputs);
            ValidationResult validation = ValidateStep(timeStep, inputs);
            if (!validation.IsValid)
            {
                return new HydraulicTransientStepResult(CreateSnapshot(), validation, 0);
            }

            int count = geometry_.Cells.Count;
            Checkpoint checkpoint = CaptureCheckpoint();
            if (specification_.Hydraulics.DynamicsMode == HydraulicDynamicsMode.Disabled)
            {
                if (heatTransfer_ != null)
                {
                    ValidationResult thermalValidation = heatTransfer_.Advance(
                        timeStep, geometry_, internalDensity_, annularDensity_, internalFlow_, annularFlow_, openAnnularArea_,
                        inputs.InletFluidTemperature);
                    validation.Merge(thermalValidation);
                    PressureTemperatureRange range = specification_.OperatingRange;
                    if (!thermalValidation.IsValid ||
                        heatTransfer_.InternalTemperature.Any(value => value < range.MinimumTemperature || value > range.MaximumTemperature) ||
                        heatTransfer_.AnnularTemperature.Any(value => value < range.MinimumTemperature || value > range.MaximumTemperature))
                    {
                        if (thermalValidation.IsValid)
                        {
                            validation.AddError("HEAT_PROPERTY_RANGE", "A transient fluid temperature is outside the configured PVT and rheology operating range.");
                        }
                        Restore(checkpoint);
                        return new HydraulicTransientStepResult(CreateSnapshot(), validation, 0);
                    }
                }
                time_ += timeStep;
                RefreshLiquidLevels(inputs.AnnulusAutoFill ?? annulusAutoFillEnabled_, countAutoFill: true);
                return new HydraulicTransientStepResult(CreateSnapshot(), validation, 0);
            }
            double[] axialWall = CopyOrZero(inputs.PipeAxialVelocity, count);
            double[] angularWall = CopyOrZero(inputs.PipeAngularVelocity, count);
            double[] eccentricity = CopyOrZero(inputs.PipeEccentricity, count);
            double[] requestedBed = inputs.DepositedBedArea?.ToArray() ?? (double[])bedArea_.Clone();
            bool unchangedBed = SameField(requestedBed, bedArea_);
            bool unchangedSuspension = inputs.SuspendedVolumeFraction == null ||
                SameField(inputs.SuspendedVolumeFraction, suspendedVolumeFraction_);
            bool unchangedPack = inputs.PackedCuttingsAreaFraction == null ||
                SameField(inputs.PackedCuttingsAreaFraction, packedCuttingsAreaFraction_);
            bool unchangedBedObstruction = inputs.BedObstructionAreaFraction == null ||
                SameField(inputs.BedObstructionAreaFraction, bedObstructionAreaFraction_);
            if (!UpdateOpenArea(requestedBed, validation))
            {
                Restore(checkpoint);
                return new HydraulicTransientStepResult(CreateSnapshot(), validation, 0);
            }
            if (inputs.SuspendedVolumeFraction != null &&
                !SetSuspendedVolumeFraction(inputs.SuspendedVolumeFraction, validation))
            {
                Restore(checkpoint);
                return new HydraulicTransientStepResult(CreateSnapshot(), validation, 0);
            }
            if (inputs.PackedCuttingsAreaFraction != null)
            {
                packedCuttingsAreaFraction_ = inputs.PackedCuttingsAreaFraction.ToArray();
            }
            if (inputs.BedObstructionAreaFraction != null)
            {
                bedObstructionAreaFraction_ = inputs.BedObstructionAreaFraction.ToArray();
            }
            if (specification_.Hydraulics.DynamicsMode == HydraulicDynamicsMode.SteadyState)
            {
                return AdvanceSteadyState(
                    timeStep, inputs, axialWall, angularWall, eccentricity, checkpoint, validation);
            }
            bool quiescent = IsQuiescent(inputs, axialWall, angularWall);
            if (unchangedBed && unchangedSuspension && unchangedPack && unchangedBedObstruction && quiescent)
            {
                return AdvanceQuiescent(timeStep, inputs, axialWall, angularWall, checkpoint, validation);
            }
            double stableStep = CalculateStableTimeStep();
            int substeps = (int)System.Math.Ceiling(timeStep / stableStep);
            if (substeps > specification_.Hydraulics.MaximumTransientSubsteps)
            {
                validation.AddError("HYDRAULIC_TRANSIENT_SUBSTEPS", "The requested interval exceeds the configured hydraulic substep limit.");
                Restore(checkpoint);
                return new HydraulicTransientStepResult(CreateSnapshot(), validation, 0);
            }
            double substep = timeStep / substeps;

            for (int step = 0; step < substeps; step++)
            {
                if (!AdvanceSubstep(substep, inputs.InletVolumetricFlowRate, inputs.AnnularOutletPressure,
                        axialWall, angularWall, eccentricity,
                        inputs.CurrentBitDepth ?? geometry_.ActiveLength,
                        inputs.CurrentBottomHoleDepth ?? specification_.Initialization.BottomHoleDepth,
                        inputs.BitAxialVelocity ?? axialWall[^1],
                        inputs.AnnulusAutoFill ?? annulusAutoFillEnabled_,
                        inputs.PassiveInletSupplyPressure,
                        inputs.InletMudPropertyCorrection ?? MudPropertyCorrection.Reference,
                        inputs.InletFluidTemperature,
                        inputs.InternalFillConfirmation, validation))
                {
                    Restore(checkpoint);
                    return new HydraulicTransientStepResult(CreateSnapshot(), validation, step);
                }
            }
            RefreshLiquidLevels(inputs.AnnulusAutoFill ?? annulusAutoFillEnabled_, countAutoFill: true);

            double residual = TotalMass() - initialMass_ - cumulativeBoundaryMass_;
            double scale = System.Math.Max(initialMass_, 1.0);
            if (System.Math.Abs(residual) > specification_.Hydraulics.RelativeMassResidualTolerance * scale)
            {
                validation.AddError("HYDRAULIC_MASS_RESIDUAL", $"Whole-system fluid-mass residual {residual:R} kg exceeds tolerance.");
                Restore(checkpoint);
            }
            return new HydraulicTransientStepResult(CreateSnapshot(), validation, substeps);
        }

        private HydraulicTransientStepResult AdvanceQuiescent(
            double timeStep,
            HydraulicTransientInputs inputs,
            double[] axialWall,
            double[] angularWall,
            Checkpoint checkpoint,
            ValidationResult validation)
        {
            int substeps = heatTransfer_ == null && subBitGelPressure_ == null
                ? 1
                : (int)System.Math.Ceiling(timeStep / CalculateStableTimeStep());
            if (substeps > specification_.Hydraulics.MaximumTransientSubsteps)
            {
                validation.AddError("HYDRAULIC_TRANSIENT_SUBSTEPS", "The requested interval exceeds the configured hydraulic substep limit.");
                Restore(checkpoint);
                return new HydraulicTransientStepResult(CreateSnapshot(), validation, 0);
            }

            double substep = timeStep / substeps;
            for (int step = 0; step < substeps; step++)
            {
                UpdateFullWellGel(substep, axialWall, angularWall);
                if (subBitGelPressure_ != null && !subBitGelPressure_.Advance(
                        substep,
                        inputs.CurrentBitDepth ?? geometry_.ActiveLength,
                        inputs.CurrentBottomHoleDepth ?? specification_.Initialization.BottomHoleDepth,
                        0.0,
                        annularBitPressure_,
                        specification_.ConfiguredBitDiameter ?? geometry_.Cells[^1].WellboreInsideDiameter,
                        geometry_.Cells[^1].Inclination,
                        AnnularTemperature(geometry_.Cells.Count - 1),
                        specification_.Hydraulics.Gravity,
                        Pvt(false, geometry_.Cells.Count - 1),
                        specification_.Rheology,
                        MudCorrection(false, geometry_.Cells.Count - 1),
                        specification_.OperatingRange,
                        validation))
                {
                    Restore(checkpoint);
                    return new HydraulicTransientStepResult(CreateSnapshot(), validation, step);
                }
                if (heatTransfer_ != null)
                {
                    ValidationResult thermalValidation = heatTransfer_.Advance(
                        substep, geometry_, internalDensity_, annularDensity_, internalFlow_, annularFlow_, openAnnularArea_,
                        inputs.InletFluidTemperature);
                    validation.Merge(thermalValidation);
                    PressureTemperatureRange range = specification_.OperatingRange;
                    if (!thermalValidation.IsValid ||
                        heatTransfer_.InternalTemperature.Any(value => value < range.MinimumTemperature || value > range.MaximumTemperature) ||
                        heatTransfer_.AnnularTemperature.Any(value => value < range.MinimumTemperature || value > range.MaximumTemperature) ||
                        !UpdatePropertiesFromMass(validation))
                    {
                        if (thermalValidation.IsValid && !validation.Issues.Any(issue => issue.Code == "HYDRAULIC_DENSITY_RANGE"))
                        {
                            validation.AddError("HEAT_PROPERTY_RANGE", "A quiescent fluid temperature is outside the configured PVT and rheology operating range.");
                        }
                        Restore(checkpoint);
                        return new HydraulicTransientStepResult(CreateSnapshot(), validation, step);
                    }
                }
            }
            time_ += timeStep;
            RefreshLiquidLevels(inputs.AnnulusAutoFill ?? annulusAutoFillEnabled_, countAutoFill: true);
            return new HydraulicTransientStepResult(CreateSnapshot(), validation, substeps);
        }

        private bool IsQuiescent(
            HydraulicTransientInputs inputs,
            IReadOnlyList<double> axialWall,
            IReadOnlyList<double> angularWall)
        {
            const double tolerance = 1.0e-14;
            return System.Math.Abs(inputs.InletVolumetricFlowRate) <= tolerance &&
                (inputs.PassiveInletSupplyPressure is not double supplyPressure ||
                 inletPressure_ >= supplyPressure - specification_.Hydraulics.PressureTolerance) &&
                (subBitGelPressure_ == null ||
                 System.Math.Abs(inputs.BitAxialVelocity ?? axialWall[^1]) <= tolerance) &&
                internalFlow_.All(value => System.Math.Abs(value) <= tolerance) &&
                annularFlow_.All(value => System.Math.Abs(value) <= tolerance) &&
                axialWall.All(value => System.Math.Abs(value) <= tolerance) &&
                angularWall.All(value => System.Math.Abs(value) <= tolerance);
        }

        private static bool SameField(IReadOnlyList<double> left, IReadOnlyList<double> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }
            for (int index = 0; index < left.Count; index++)
            {
                if (left[index] != right[index])
                {
                    return false;
                }
            }
            return true;
        }

        private HydraulicTransientStepResult AdvanceSteadyState(
            double timeStep,
            HydraulicTransientInputs inputs,
            double[] axialWall,
            double[] angularWall,
            double[] eccentricity,
            Checkpoint checkpoint,
            ValidationResult validation)
        {
            HydraulicSteadyResult steady = SolveCurrentSteadyState(inputs, axialWall, angularWall, eccentricity);
            validation.Merge(steady.Validation);
            if (!steady.IsSuccess)
            {
                Restore(checkpoint);
                return new HydraulicTransientStepResult(CreateSnapshot(), validation, 0);
            }
            ApplySteadyState(steady.Snapshot!);

            if (heatTransfer_ != null)
            {
                ValidationResult thermalValidation = heatTransfer_.Advance(
                    timeStep, geometry_, internalDensity_, annularDensity_, internalFlow_, annularFlow_, openAnnularArea_,
                    inputs.InletFluidTemperature);
                validation.Merge(thermalValidation);
                PressureTemperatureRange range = specification_.OperatingRange;
                if (!thermalValidation.IsValid ||
                    heatTransfer_.InternalTemperature.Any(value => value < range.MinimumTemperature || value > range.MaximumTemperature) ||
                    heatTransfer_.AnnularTemperature.Any(value => value < range.MinimumTemperature || value > range.MaximumTemperature))
                {
                    if (thermalValidation.IsValid)
                    {
                        validation.AddError("HEAT_PROPERTY_RANGE", "A transient fluid temperature is outside the configured PVT and rheology operating range.");
                    }
                    Restore(checkpoint);
                    return new HydraulicTransientStepResult(CreateSnapshot(), validation, 0);
                }
                steady = SolveCurrentSteadyState(inputs, axialWall, angularWall, eccentricity);
                validation.Merge(steady.Validation);
                if (!steady.IsSuccess)
                {
                    Restore(checkpoint);
                    return new HydraulicTransientStepResult(CreateSnapshot(), validation, 0);
                }
                ApplySteadyState(steady.Snapshot!);
            }

            // The steady solver applies the requested boundary immediately. Keep the
            // command-feedback channel consistent with that solved state; otherwise a
            // transient-to-steady projection continues to report the last transient
            // inlet flow even after a pump command changes.
            appliedInletFlowRate_ = inputs.InletVolumetricFlowRate;
            time_ += timeStep;
            cumulativeBoundaryMass_ = TotalMass() - initialMass_;
            AdvanceLiquidInventories(
                timeStep,
                internalFlow_[0],
                internalFlow_[^1],
                annularFlow_[0],
                annularFlow_[^1],
                inputs.AnnulusAutoFill ?? annulusAutoFillEnabled_);
            RefreshLiquidLevels(inputs.AnnulusAutoFill ?? annulusAutoFillEnabled_, countAutoFill: true);
            return new HydraulicTransientStepResult(CreateSnapshot(), validation, 1);
        }

        private HydraulicSteadyResult SolveCurrentSteadyState(
            HydraulicTransientInputs inputs,
            IReadOnlyList<double> axialWall,
            IReadOnlyList<double> angularWall,
            IReadOnlyList<double> eccentricity)
        {
            return HydraulicSteadyStateSolver.Solve(
                specification_,
                geometry_,
                new HydraulicSteadyInputs(
                    inputs.InletVolumetricFlowRate,
                    inputs.AnnularOutletPressure,
                    axialWall,
                    angularWall,
                    bedArea_,
                    eccentricity,
                    suspendedVolumeFraction_,
                    Enumerable.Range(0, geometry_.Cells.Count).Select(InternalTemperature).ToArray(),
                    Enumerable.Range(0, geometry_.Cells.Count).Select(AnnularTemperature).ToArray()));
        }

        private void ApplySteadyState(HydraulicSteadySnapshot steady)
        {
            int count = geometry_.Cells.Count;
            openAnnularArea_ = steady.OpenAnnularArea.ToArray();
            internalFrictionGradient_ = steady.InternalFrictionGradient.ToArray();
            annularFrictionGradient_ = steady.AnnularFrictionGradient.ToArray();
            for (int index = 0; index < count; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                internalPressure_[index] = 0.5 * (steady.InternalFacePressure[index] + steady.InternalFacePressure[index + 1]);
                annularPressure_[index] = 0.5 * (steady.AnnularFacePressure[index] + steady.AnnularFacePressure[index + 1]);
                internalDensity_[index] = steady.InternalCellDensity[index];
                annularDensity_[index] = steady.AnnularCellDensity[index];
                internalMass_[index] = internalDensity_[index] * cell.InternalArea * cell.Length;
                annularMass_[index] = annularDensity_[index] * openAnnularArea_[index] * cell.Length;
            }
            UpdateMixtureDensity();
            Array.Fill(internalFlow_, steady.VolumetricFlowRate);
            Array.Fill(annularFlow_, -steady.VolumetricFlowRate);
            inletPressure_ = steady.InletPressure;
            internalBitPressure_ = steady.InternalPressureAboveBit;
            annularBitPressure_ = steady.AnnularPressureAboveBit;
            if (specification_.FloatValve != null)
            {
                FloatValveResult valve = FloatValve.Apply(
                    internalBitPressure_, annularBitPressure_,
                    specification_.FloatValve.PressureTolerance, steady.VolumetricFlowRate);
                floatValveOpen_ = valve.IsOpen;
                floatValvePressureAbove_ = valve.PressureAbove;
                floatValvePressureBelow_ = valve.PressureBelow;
                floatValveFlowRate_ = valve.VolumetricFlowRate;
            }
        }

        private bool AdvanceSubstep(double timeStep, double inletFlow, double outletPressure,
            double[] axialWall, double[] angularWall, double[] eccentricity,
            double currentBitDepth, double currentBottomHoleDepth, double bitAxialVelocity,
            bool annulusAutoFill,
            double? passiveInletSupplyPressure,
            MudPropertyCorrection inletMudCorrection,
            double? inletFluidTemperature,
            InternalFillConfirmationMode internalFillConfirmation,
            ValidationResult validation)
        {
            int count = geometry_.Cells.Count;
            ApplyInternalFillConfirmation(internalFillConfirmation, annulusAutoFill);
            bool preserveSuppliedFullInternalColumn =
                InternalLiquidColumnIsFull() &&
                inletFlow > 1.0e-12;
            if (inletFlow > 1.0e-12 &&
                (internalFillConfirmation == InternalFillConfirmationMode.AwaitingPressureConfirmation ||
                 !InternalLiquidColumnIsFull()))
            {
                appliedInletFlowRate_ = inletFlow;
                AdvancePartialInternalFill(timeStep, inletFlow, annulusAutoFill, axialWall, angularWall);
                // This branch applies no momentum update, so no wall friction acts on the string.
                internalFrictionGradient_ = new double[count];
                annularFrictionGradient_ = new double[count];
                return true;
            }
            double[] newInternalFlow = (double[])internalFlow_.Clone();
            double[] newAnnularFlow = (double[])annularFlow_.Clone();
            double previousInletFlow = internalFlow_[0];
            bool passiveInletBoundary = false;
            newInternalFlow[0] = inletFlow;
            double[] newInternalFriction = new double[count];
            double[] newAnnularFriction = new double[count];

            for (int face = 1; face < count; face++)
            {
                double predictedInternalFlow = AdvanceInteriorFace(
                    HydraulicConduit.CircularPipe,
                    face,
                    internalFlow_[face],
                    internalPressure_[face - 1],
                    internalPressure_[face],
                    internalDensity_[face - 1],
                    internalDensity_[face],
                    geometry_.Cells[face - 1].InternalArea,
                    geometry_.Cells[face].InternalArea,
                    geometry_.Cells[face - 1].InternalHydraulicDiameter,
                    geometry_.Cells[face].InternalHydraulicDiameter,
                    InternalTemperature(face - 1),
                    InternalTemperature(face),
                    axialWall[face - 1],
                    axialWall[face],
                    0.0,
                    0.0,
                    0.0,
                    0.0,
                    specification_.Hydraulics.InternalFrictionMultiplier,
                    timeStep,
                    newInternalFriction);
                newInternalFlow[face] = predictedInternalFlow;
                newAnnularFlow[face] = AdvanceInteriorFace(
                    HydraulicConduit.ConcentricAnnulus,
                    face,
                    annularFlow_[face],
                    annularPressure_[face - 1],
                    annularPressure_[face],
                    annularMixtureDensity_[face - 1],
                    annularMixtureDensity_[face],
                    openAnnularArea_[face - 1],
                    openAnnularArea_[face],
                    EquivalentHydraulicDiameter(face - 1),
                    EquivalentHydraulicDiameter(face),
                    AnnularTemperature(face - 1),
                    AnnularTemperature(face),
                    axialWall[face - 1],
                    axialWall[face],
                    0.5 * geometry_.Cells[face - 1].DrillStringOutsideDiameter * angularWall[face - 1],
                    0.5 * geometry_.Cells[face].DrillStringOutsideDiameter * angularWall[face],
                    eccentricity[face - 1],
                    eccentricity[face],
                    specification_.Hydraulics.AnnularFrictionMultiplier,
                    timeStep,
                    newAnnularFriction);
            }

            HydraulicCellGeometry topCell = geometry_.Cells[0];
            double topHalfLength = 0.5 * topCell.Length;
            HydraulicLossResult topAnnularLoss = CellLoss(HydraulicConduit.ConcentricAnnulus, 0,
                annularFlow_[0], annularMixtureDensity_[0], openAnnularArea_[0], EquivalentHydraulicDiameter(0),
                AnnularTemperature(0), axialWall[0],
                0.5 * topCell.DrillStringOutsideDiameter * angularWall[0],
                specification_.Hydraulics.AnnularFrictionMultiplier, eccentricity[0]);
            double annularTopAcceleration = openAnnularArea_[0] / (annularMixtureDensity_[0] * topHalfLength) *
                (outletPressure - annularPressure_[0] +
                    annularMixtureDensity_[0] * specification_.Hydraulics.Gravity * System.Math.Cos(topCell.Inclination) * topHalfLength -
                    topAnnularLoss.PressureGradient * topHalfLength);
            newAnnularFlow[0] = annularFlow_[0] + timeStep * annularTopAcceleration;

            HydraulicLossResult commandedInletLoss = CellLoss(HydraulicConduit.CircularPipe, 0,
                inletFlow, internalDensity_[0], topCell.InternalArea, topCell.InternalHydraulicDiameter,
                InternalTemperature(0), axialWall[0], 0.0,
                specification_.Hydraulics.InternalFrictionMultiplier);
            double commandedInletAcceleration = (inletFlow - previousInletFlow) / timeStep;
            double requiredInletPressure = internalPressure_[0] -
                internalDensity_[0] * specification_.Hydraulics.Gravity * System.Math.Cos(topCell.Inclination) * topHalfLength +
                commandedInletLoss.PressureGradient * topHalfLength +
                internalDensity_[0] * topHalfLength / topCell.InternalArea * commandedInletAcceleration;
            // Forward prescribed flow is a lower bound: a column falling faster than the pump feeds it
            // draws make-up flow through the pump valves instead of pulling the inlet below the supply pressure.
            bool passiveInletEligible = inletFlow >= -1.0e-12;
            if (passiveInletSupplyPressure is double supplyPressure &&
                passiveInletEligible && requiredInletPressure < supplyPressure)
            {
                HydraulicLossResult passiveInletLoss = CellLoss(HydraulicConduit.CircularPipe, 0,
                    previousInletFlow, internalDensity_[0], topCell.InternalArea, topCell.InternalHydraulicDiameter,
                    InternalTemperature(0), axialWall[0], 0.0,
                    specification_.Hydraulics.InternalFrictionMultiplier);
                double passiveAcceleration = topCell.InternalArea / (internalDensity_[0] * topHalfLength) *
                    (supplyPressure - internalPressure_[0] +
                        internalDensity_[0] * specification_.Hydraulics.Gravity * System.Math.Cos(topCell.Inclination) * topHalfLength -
                        passiveInletLoss.PressureGradient * topHalfLength);
                // Triplex-pump valves admit forward make-up flow but prevent reverse discharge
                // from the standpipe back through the pump.
                newInternalFlow[0] = System.Math.Max(
                    inletFlow, System.Math.Max(0.0, previousInletFlow + timeStep * passiveAcceleration));
                passiveInletBoundary = true;
                if (!validation.Issues.Any(issue => issue.Code == "HYDRAULIC_PASSIVE_INLET_SUPPLY"))
                {
                    validation.AddWarning(
                        "HYDRAULIC_PASSIVE_INLET_SUPPLY",
                        $"The inlet switched from prescribed flow to the passive supply pressure " +
                        $"{supplyPressure:R} Pa because the commanded flow would require {requiredInletPressure:R} Pa.");
                }
            }

            int last = count - 1;
            HydraulicCellGeometry bottomCell = geometry_.Cells[last];
            double halfLength = 0.5 * bottomCell.Length;
            HydraulicLossResult internalBottomLoss = CellLoss(HydraulicConduit.CircularPipe, last,
                internalFlow_[^1], internalDensity_[last], bottomCell.InternalArea, bottomCell.InternalHydraulicDiameter,
                InternalTemperature(last), axialWall[last], 0.0,
                specification_.Hydraulics.InternalFrictionMultiplier);
            HydraulicLossResult annularBottomLoss = CellLoss(HydraulicConduit.ConcentricAnnulus, last,
                annularFlow_[^1], annularMixtureDensity_[last], openAnnularArea_[last], EquivalentHydraulicDiameter(last),
                AnnularTemperature(last), axialWall[last],
                0.5 * bottomCell.DrillStringOutsideDiameter * angularWall[last],
                specification_.Hydraulics.AnnularFrictionMultiplier, eccentricity[last]);
            internalBitPressure_ = internalPressure_[last] +
                (internalDensity_[last] * specification_.Hydraulics.Gravity * System.Math.Cos(bottomCell.Inclination) -
                internalBottomLoss.PressureGradient) * halfLength;
            annularBitPressure_ = annularPressure_[last] +
                (annularMixtureDensity_[last] * specification_.Hydraulics.Gravity * System.Math.Cos(bottomCell.Inclination) -
                annularBottomLoss.PressureGradient) * halfLength;
            newInternalFriction[0] += 0.5 * commandedInletLoss.PressureGradient;
            newAnnularFriction[0] += 0.5 * topAnnularLoss.PressureGradient;
            newInternalFriction[last] += 0.5 * internalBottomLoss.PressureGradient;
            newAnnularFriction[last] += 0.5 * annularBottomLoss.PressureGradient;

            if (subBitGelPressure_ != null && !subBitGelPressure_.Advance(
                    timeStep,
                    currentBitDepth,
                    currentBottomHoleDepth,
                    bitAxialVelocity,
                    annularBitPressure_,
                    specification_.ConfiguredBitDiameter ?? bottomCell.WellboreInsideDiameter,
                    bottomCell.Inclination,
                    AnnularTemperature(last),
                    specification_.Hydraulics.Gravity,
                    Pvt(false, last),
                    specification_.Rheology,
                    MudCorrection(false, last),
                    specification_.OperatingRange,
                    validation))
            {
                return false;
            }
            double bitFlow = internalFlow_[^1];
            double bitRestrictionDensity = 0.5 * (internalDensity_[last] + annularDensity_[last]);
            double bitInertialDensity = 0.5 * (internalDensity_[last] + annularMixtureDensity_[last]);
            double bitArea = System.Math.Min(bottomCell.InternalArea, openAnnularArea_[last]);
            double bitInertanceLength = bottomCell.Length;
            double bitDownstreamPressure = subBitGelPressure_?.Snapshot?.PressureBelowBit ?? annularBitPressure_;
            double bitAccelerationFactor = timeStep * bitArea /
                (bitInertialDensity * bitInertanceLength);
            double internalBulkModulus = Pvt(true, last).BulkModulus(
                internalPressure_[last], InternalTemperature(last));
            double annularBulkModulus = Pvt(false, last).BulkModulus(
                annularPressure_[last], AnnularTemperature(last));
            double internalStorageImpedance = timeStep * internalBulkModulus /
                (bottomCell.InternalArea * bottomCell.Length);
            double annularStorageImpedance = timeStep * annularBulkModulus /
                (openAnnularArea_[last] * bottomCell.Length);
            double storageImpedance = internalStorageImpedance + annularStorageImpedance;
            double internalWaveSpeed = System.Math.Sqrt(internalBulkModulus / internalDensity_[last]);
            double annularWaveSpeed = System.Math.Sqrt(annularBulkModulus / annularMixtureDensity_[last]);
            double characteristicImpedance =
                internalDensity_[last] * internalWaveSpeed / bottomCell.InternalArea +
                annularMixtureDensity_[last] * annularWaveSpeed / openAnnularArea_[last];
            double effectiveAccelerationFactor = 1.0 /
                (1.0 / bitAccelerationFactor + storageImpedance + characteristicImpedance);
            double internalSupplyFlow = newInternalFlow[last];
            double annularDischargeFlow = -newAnnularFlow[last];
            double storageCorrectedPressureDrive =
                internalBitPressure_ - bitDownstreamPressure +
                internalStorageImpedance * (internalSupplyFlow - bitFlow) +
                annularStorageImpedance * (annularDischargeFlow - bitFlow);
            double unitFlowPressureDrop = LocalizedLoss(bitRestrictionDensity, 1.0).Total;
            double updatedBitFlow = AdvanceLocalizedRestrictionImplicit(
                bitFlow,
                effectiveAccelerationFactor,
                storageCorrectedPressureDrive,
                unitFlowPressureDrop);
            if (specification_.FloatValve is FloatValveSpecification floatValve)
            {
                FloatValveResult valve = FloatValve.Apply(
                    internalBitPressure_, bitDownstreamPressure, floatValve.PressureTolerance, updatedBitFlow);
                updatedBitFlow = valve.VolumetricFlowRate;
                floatValveOpen_ = valve.IsOpen;
                floatValvePressureAbove_ = valve.PressureAbove;
                floatValvePressureBelow_ = valve.PressureBelow;
                floatValveFlowRate_ = valve.VolumetricFlowRate;
            }
            newInternalFlow[^1] = updatedBitFlow;
            newAnnularFlow[^1] = -updatedBitFlow;

            double[] internalFlux = new double[count + 1];
            double[] annularFlux = new double[count + 1];
            for (int face = 0; face <= count; face++)
            {
                internalFlux[face] = InternalMassFlux(face, newInternalFlow[face], annularDensity_[last],
                    inletMudCorrection, inletFluidTemperature ?? InternalTemperature(0));
                annularFlux[face] = AnnularMassFlux(face, newAnnularFlow[face], internalDensity_[last],
                    inletMudCorrection, inletFluidTemperature ?? AnnularTemperature(0));
            }
            double[][] newInternalCoordinates = CreateCoordinateMass(count);
            double[][] newAnnularCoordinates = CreateCoordinateMass(count);
            for (int coordinate = 0; coordinate < 4; coordinate++)
            {
                double[] internalCoordinateFlux = new double[count + 1];
                double[] annularCoordinateFlux = new double[count + 1];
                for (int face = 0; face <= count; face++)
                {
                    internalCoordinateFlux[face] = internalFlux[face] * MudCoordinateAtFace(
                        true, face, newInternalFlow[face], inletMudCorrection, coordinate);
                    annularCoordinateFlux[face] = annularFlux[face] * MudCoordinateAtFace(
                        false, face, newAnnularFlow[face], inletMudCorrection, coordinate);
                }
                for (int index = 0; index < count; index++)
                {
                    newInternalCoordinates[coordinate][index] = internalMudCoordinateMass_[coordinate][index] +
                        timeStep * (internalCoordinateFlux[index] - internalCoordinateFlux[index + 1]);
                    newAnnularCoordinates[coordinate][index] = annularMudCoordinateMass_[coordinate][index] +
                        timeStep * (annularCoordinateFlux[index] - annularCoordinateFlux[index + 1]);
                }
            }
            double[] newInternalMass = new double[count];
            double[] newAnnularMass = new double[count];
            for (int index = 0; index < count; index++)
            {
                newInternalMass[index] = internalMass_[index] + timeStep * (internalFlux[index] - internalFlux[index + 1]);
                newAnnularMass[index] = annularMass_[index] + timeStep * (annularFlux[index] - annularFlux[index + 1]);
                if (newInternalMass[index] <= 0.0 || newAnnularMass[index] <= 0.0)
                {
                    validation.AddError("HYDRAULIC_NONPOSITIVE_MASS", $"Fluid mass became nonpositive in cell {index}.");
                    return false;
                }
            }

            internalFlow_ = newInternalFlow;
            internalFrictionGradient_ = newInternalFriction;
            annularFrictionGradient_ = newAnnularFriction;
            appliedInletFlowRate_ = internalFlow_[0];
            annularFlow_ = newAnnularFlow;
            internalMass_ = newInternalMass;
            annularMass_ = newAnnularMass;
            internalMudCoordinateMass_ = newInternalCoordinates;
            annularMudCoordinateMass_ = newAnnularCoordinates;
            UpdateFullWellGel(timeStep, axialWall, angularWall);
            cumulativeBoundaryMass_ += timeStep * (internalFlux[0] + annularFlux[0]);
            time_ += timeStep;
            if (!UpdatePropertiesFromMass(validation))
            {
                return false;
            }
            if (heatTransfer_ != null)
            {
                ValidationResult thermalValidation = heatTransfer_.Advance(
                    timeStep, geometry_, internalDensity_, annularDensity_, internalFlow_, annularFlow_, openAnnularArea_,
                    inletFluidTemperature);
                validation.Merge(thermalValidation);
                PressureTemperatureRange propertyRange = specification_.OperatingRange;
                if (heatTransfer_.InternalTemperature.Any(value => value < propertyRange.MinimumTemperature || value > propertyRange.MaximumTemperature) ||
                    heatTransfer_.AnnularTemperature.Any(value => value < propertyRange.MinimumTemperature || value > propertyRange.MaximumTemperature))
                {
                    validation.AddError("HEAT_PROPERTY_RANGE", "A transient fluid temperature is outside the configured PVT and rheology operating range.");
                    return false;
                }
                if (!thermalValidation.IsValid || !UpdatePropertiesFromMass(validation))
                {
                    return false;
                }
            }

            AdvanceLiquidInventories(
                timeStep,
                internalFlow_[0],
                internalFlow_[^1],
                annularFlow_[0],
                annularFlow_[^1],
                annulusAutoFill);
            if (preserveSuppliedFullInternalColumn)
            {
                // Once the string is full, the transient cell masses already represent pressure
                // compression. Reinterpreting their short-period inlet/bit flow imbalance as an
                // unpressurised free-surface movement double-counts that storage. The error is
                // amplified by pipe above RTE because its capacity uses the changing top-cell
                // density, and it can repeatedly switch a circulating string into partial-fill
                // mode. A genuinely empty added stand is unaffected: ReconfigureStringTop leaves
                // the column non-full before the next hydraulic step.
                trackedInternalLiquidMass_ = MassBelowLevel(InternalTopDepth(), isInternal: true);
            }

            internalBottomLoss = CellLoss(HydraulicConduit.CircularPipe, last,
                internalFlow_[^1], internalDensity_[last], bottomCell.InternalArea, bottomCell.InternalHydraulicDiameter,
                InternalTemperature(last), axialWall[last], 0.0,
                specification_.Hydraulics.InternalFrictionMultiplier);
            annularBottomLoss = CellLoss(HydraulicConduit.ConcentricAnnulus, last,
                annularFlow_[^1], annularMixtureDensity_[last], openAnnularArea_[last], EquivalentHydraulicDiameter(last),
                AnnularTemperature(last), axialWall[last],
                0.5 * bottomCell.DrillStringOutsideDiameter * angularWall[last],
                specification_.Hydraulics.AnnularFrictionMultiplier, eccentricity[last]);
            internalBitPressure_ = internalPressure_[last] +
                (internalDensity_[last] * specification_.Hydraulics.Gravity * System.Math.Cos(bottomCell.Inclination) -
                internalBottomLoss.PressureGradient) * halfLength;
            annularBitPressure_ = annularPressure_[last] +
                (annularMixtureDensity_[last] * specification_.Hydraulics.Gravity * System.Math.Cos(bottomCell.Inclination) -
                annularBottomLoss.PressureGradient) * halfLength;

            if (specification_.FloatValve is FloatValveSpecification finalFloatValve)
            {
                double finalBitDownstreamPressure =
                    subBitGelPressure_?.Snapshot?.PressureBelowBit ?? annularBitPressure_;
                FloatValveResult finalValve = FloatValve.Apply(
                    internalBitPressure_, finalBitDownstreamPressure,
                    finalFloatValve.PressureTolerance, internalFlow_[^1]);
                floatValveOpen_ = finalValve.IsOpen;
                floatValvePressureAbove_ = finalValve.PressureAbove;
                floatValvePressureBelow_ = finalValve.PressureBelow;
                floatValveFlowRate_ = finalValve.VolumetricFlowRate;
            }

            double actualInletFlow = internalFlow_[0];
            double inletAcceleration = (actualInletFlow - previousInletFlow) / timeStep;
            HydraulicLossResult inletLoss = CellLoss(HydraulicConduit.CircularPipe, 0,
                actualInletFlow, internalDensity_[0], topCell.InternalArea, topCell.InternalHydraulicDiameter,
                InternalTemperature(0), axialWall[0], 0.0,
                specification_.Hydraulics.InternalFrictionMultiplier);
            double calculatedInletPressure = internalPressure_[0] -
                internalDensity_[0] * specification_.Hydraulics.Gravity * System.Math.Cos(topCell.Inclination) * topHalfLength +
                inletLoss.PressureGradient * topHalfLength +
                internalDensity_[0] * topHalfLength / topCell.InternalArea * inletAcceleration;
            PressureTemperatureRange range = specification_.OperatingRange;
            if (passiveInletEligible &&
                passiveInletSupplyPressure is double finalSupplyPressure &&
                calculatedInletPressure < finalSupplyPressure)
            {
                passiveInletBoundary = true;
                if (!validation.Issues.Any(issue => issue.Code == "HYDRAULIC_PASSIVE_INLET_SUPPLY"))
                {
                    validation.AddWarning(
                        "HYDRAULIC_PASSIVE_INLET_SUPPLY",
                        $"The inlet switched from prescribed flow to the passive supply pressure " +
                        $"{finalSupplyPressure:R} Pa after the transient face update would require " +
                        $"{calculatedInletPressure:R} Pa.");
                }
            }
            if (passiveInletBoundary)
            {
                calculatedInletPressure = passiveInletSupplyPressure!.Value;
            }
            if (!ValidationNumbers.IsFinite(calculatedInletPressure))
            {
                validation.AddError(
                    "HYDRAULIC_INLET_PRESSURE_NONPHYSICAL",
                    $"The derived transient inlet pressure must remain finite; calculated {calculatedInletPressure:R} Pa.");
                return false;
            }
            if (calculatedInletPressure <= 0.0)
            {
                validation.AddError(
                    "HYDRAULIC_INLET_PRESSURE_NONPHYSICAL",
                    $"The derived transient inlet pressure must remain positive; calculated {calculatedInletPressure:R} Pa.");
                return false;
            }
            inletPressure_ = calculatedInletPressure;
            if (internalBitPressure_ < range.MinimumPressure || internalBitPressure_ > range.MaximumPressure ||
                annularBitPressure_ < range.MinimumPressure || annularBitPressure_ > range.MaximumPressure)
            {
                validation.AddError(
                    "HYDRAULIC_BOUNDARY_PROPERTY_RANGE",
                    $"A transient bit pressure is outside the configured PVT and rheology range " +
                    $"[{range.MinimumPressure:R}, {range.MaximumPressure:R}] Pa: " +
                    $"internal-above-bit={internalBitPressure_:R} Pa, annular-above-bit={annularBitPressure_:R} Pa.");
                return false;
            }
            return true;
        }

        private double AdvanceInteriorFace(
            HydraulicConduit conduit,
            int face,
            double flow,
            double upstreamPressure,
            double downstreamPressure,
            double upstreamDensity,
            double downstreamDensity,
            double upstreamArea,
            double downstreamArea,
            double upstreamDiameter,
            double downstreamDiameter,
            double upstreamTemperature,
            double downstreamTemperature,
            double upstreamWallAxial,
            double downstreamWallAxial,
            double upstreamWallTangential,
            double downstreamWallTangential,
            double upstreamEccentricity,
            double downstreamEccentricity,
            double multiplier,
            double timeStep,
            double[] cellFriction)
        {
            HydraulicCellGeometry upstreamCell = geometry_.Cells[face - 1];
            HydraulicCellGeometry downstreamCell = geometry_.Cells[face];
            double upstreamLength = 0.5 * upstreamCell.Length;
            double downstreamLength = 0.5 * downstreamCell.Length;
            double length = upstreamLength + downstreamLength;
            double density = (upstreamDensity * upstreamLength + downstreamDensity * downstreamLength) / length;
            double area = 2.0 * upstreamArea * downstreamArea / (upstreamArea + downstreamArea);
            HydraulicLossResult upstreamLoss = EvaluateLoss(conduit, face - 1, upstreamCell, flow, upstreamPressure, upstreamDensity,
                upstreamArea, upstreamDiameter, upstreamTemperature, upstreamWallAxial, upstreamWallTangential,
                upstreamEccentricity, multiplier);
            HydraulicLossResult downstreamLoss = EvaluateLoss(conduit, face, downstreamCell, flow, downstreamPressure, downstreamDensity,
                downstreamArea, downstreamDiameter, downstreamTemperature, downstreamWallAxial, downstreamWallTangential,
                downstreamEccentricity, multiplier);
            double gravity = specification_.Hydraulics.Gravity * (
                upstreamDensity * System.Math.Cos(upstreamCell.Inclination) * upstreamLength +
                downstreamDensity * System.Math.Cos(downstreamCell.Inclination) * downstreamLength);
            double friction = upstreamLoss.PressureGradient * upstreamLength + downstreamLoss.PressureGradient * downstreamLength;
            // Each cell's friction is the length-weighted mean of the two half-cells the faces use.
            cellFriction[face - 1] += 0.5 * upstreamLoss.PressureGradient;
            cellFriction[face] += 0.5 * downstreamLoss.PressureGradient;
            double acceleration = area / (density * length) * (upstreamPressure - downstreamPressure + gravity - friction);
            return flow + timeStep * acceleration;
        }

        private HydraulicLossResult CellLoss(HydraulicConduit conduit, int cellIndex, double flow, double density,
            double area, double diameter, double temperature, double wallAxial, double wallTangential, double multiplier,
            double eccentricity = 0.0)
        {
            double pressure = conduit == HydraulicConduit.CircularPipe
                ? internalPressure_[cellIndex]
                : annularPressure_[cellIndex];
            return EvaluateLoss(conduit, cellIndex, geometry_.Cells[cellIndex], flow, pressure, density, area, diameter,
                temperature, wallAxial, wallTangential, eccentricity, multiplier);
        }

        private HydraulicLossResult EvaluateLoss(HydraulicConduit conduit, int cellIndex, HydraulicCellGeometry cell,
            double flow, double pressure, double density,
            double area, double diameter, double temperature, double wallAxial, double wallTangential,
            double eccentricity, double multiplier)
        {
            PowerLawProperties rheology = Rheology(
                conduit == HydraulicConduit.CircularPipe, cellIndex, pressure, temperature, 1.0);
            double effectiveOuterDiameter = cell.DrillStringOutsideDiameter + diameter;
            double angularVelocity = 2.0 * wallTangential / cell.DrillStringOutsideDiameter;
            HydraulicLossResult loss = conduit == HydraulicConduit.ConcentricAnnulus &&
                specification_.Hydraulics.AnnularPressureLossModel == AnnularPressureLossModel.ThesisEccentricRotationClinging
                ? ThesisAnnularPressureLoss.Evaluate(
                    density,
                    rheology.ConsistencyIndex,
                    rheology.FlowIndex,
                    specification_.Rheology.MinimumShearRate,
                    effectiveOuterDiameter,
                    cell.DrillStringOutsideDiameter,
                    flow / area,
                    wallAxial,
                    angularVelocity,
                    LimitEccentricity(cell, effectiveOuterDiameter, eccentricity),
                    multiplier,
                    rheology.YieldStress)
                : RheologyWallLoss.Evaluate(conduit, density, rheology,
                    diameter, flow / area, wallAxial, wallTangential, multiplier);
            if (conduit == HydraulicConduit.ConcentricAnnulus &&
                specification_.Cuttings?.PackOff is AnnularPackOffSpecification packOff &&
                packedCuttingsAreaFraction_[cellIndex] > 0.0)
            {
                double velocity = flow / area;
                double shearRate = System.Math.Max(
                    System.Math.Abs(velocity) / System.Math.Max(diameter, 1.0e-12),
                    specification_.Rheology.MinimumShearRate);
                double effectiveViscosity = rheology.ConsistencyIndex *
                    System.Math.Pow(shearRate, rheology.FlowIndex - 1.0) +
                    rheology.YieldStress / shearRate;
                AnnularPackOffHydraulicResult packLoss = AnnularPackOffHydraulics.Evaluate(
                    packOff,
                    packedCuttingsAreaFraction_[cellIndex],
                    cell.Inclination,
                    density,
                    effectiveViscosity,
                    velocity);
                double signedPackGradient = SignedRestrictionGradient(
                    packLoss.PressureGradient, velocity);
                loss = loss with { PressureGradient = loss.PressureGradient + signedPackGradient };
            }
            if (conduit == HydraulicConduit.ConcentricAnnulus &&
                specification_.Cuttings?.BedObstruction is HighInclinationBedObstructionSpecification obstruction &&
                bedObstructionAreaFraction_[cellIndex] > 0.0)
            {
                double velocity = flow / area;
                double shearRate = System.Math.Max(
                    System.Math.Abs(velocity) / System.Math.Max(diameter, 1.0e-12),
                    specification_.Rheology.MinimumShearRate);
                double effectiveViscosity = rheology.ConsistencyIndex *
                    System.Math.Pow(shearRate, rheology.FlowIndex - 1.0) +
                    rheology.YieldStress / shearRate;
                BedObstructionHydraulicResult obstructionLoss = BedObstructionHydraulics.Evaluate(
                    obstruction,
                    bedObstructionAreaFraction_[cellIndex],
                    cell.Inclination,
                    density,
                    effectiveViscosity,
                    velocity);
                double signedObstructionGradient = SignedRestrictionGradient(
                    obstructionLoss.PressureGradient, velocity);
                loss = loss with
                {
                    PressureGradient = loss.PressureGradient + signedObstructionGradient
                };
            }
            if (conduit != HydraulicConduit.ConcentricAnnulus || cell.ToolJoint is not ToolJointSpecification toolJoint)
            {
                return loss;
            }
            ToolJointHydraulicLossResult toolJointLoss = ToolJointAnnularLoss.Evaluate(
                density,
                rheology.ConsistencyIndex,
                rheology.FlowIndex,
                specification_.Rheology.MinimumShearRate,
                effectiveOuterDiameter,
                cell.DrillStringOutsideDiameter,
                toolJoint,
                flow,
                wallAxial,
                angularVelocity,
                multiplier,
                rheology.YieldStress);
            return loss with
            {
                PressureGradient = loss.PressureGradient + toolJointLoss.PressureGradient,
                ToolJointPressureGradient = toolJointLoss.PressureGradient,
                ToolJointReynoldsNumber = toolJointLoss.GeneralizedReynoldsNumber,
                ToolJointTaylorNumber = toolJointLoss.TaylorNumber,
                ToolJointEnvelopeLimited = toolJointLoss.EnvelopeLimited
            };
        }

        internal static double SignedRestrictionGradient(double magnitude, double axialVelocity) =>
            axialVelocity == 0.0 ? 0.0 : System.Math.CopySign(magnitude, axialVelocity);

        internal static double AdvanceLocalizedRestrictionImplicit(
            double previousFlow,
            double accelerationFactor,
            double pressureDrive,
            double unitFlowPressureDrop)
        {
            double unrestrictedFlow = previousFlow + accelerationFactor * pressureDrive;
            double implicitCoefficient = accelerationFactor * unitFlowPressureDrop;
            if (implicitCoefficient <= 0.0 || unrestrictedFlow == 0.0)
            {
                return unrestrictedFlow;
            }

            double magnitude = 2.0 * System.Math.Abs(unrestrictedFlow) /
                (1.0 + System.Math.Sqrt(
                    1.0 + 4.0 * implicitCoefficient * System.Math.Abs(unrestrictedFlow)));
            return System.Math.CopySign(magnitude, unrestrictedFlow);
        }

        private static double LimitEccentricity(
            HydraulicCellGeometry cell,
            double effectiveOuterDiameter,
            double eccentricity)
        {
            if (eccentricity == 0.0)
            {
                return 0.0;
            }
            double contactDiameter = cell.ToolJoint?.OutsideDiameter ?? cell.DrillStringOutsideDiameter;
            if (effectiveOuterDiameter <= contactDiameter)
            {
                return 0.0;
            }
            return System.Math.Min(
                eccentricity,
                ThesisAnnularPressureLoss.MaximumBodyEccentricity(
                    effectiveOuterDiameter,
                    cell.DrillStringOutsideDiameter,
                    contactDiameter));
        }

        private double InternalMassFlux(int face, double flow, double reverseBitInflowDensity,
            MudPropertyCorrection inletCorrection, double inletTemperature)
        {
            if (face == 0 && flow >= 0.0)
            {
                MudPropertyVariationOptions? variation = specification_.MudPropertyVariation;
                BulkMudPvtModel pvt = variation == null
                    ? specification_.Pvt
                    : inletCorrection.ApplyPvt(specification_.Pvt, variation.HighGravitySolidPvt);
                return pvt.Density(inletPressure_, inletTemperature) * flow;
            }
            if (face == internalDensity_.Length && flow < 0.0)
            {
                return reverseBitInflowDensity * flow;
            }
            int upstream = flow >= 0.0 ? System.Math.Max(0, face - 1) : System.Math.Min(internalDensity_.Length - 1, face);
            return internalDensity_[upstream] * flow;
        }

        private double AnnularMassFlux(int face, double flow, double bitInflowDensity,
            MudPropertyCorrection inletCorrection, double inletTemperature)
        {
            if (face == 0 && flow >= 0.0)
            {
                MudPropertyVariationOptions? variation = specification_.MudPropertyVariation;
                BulkMudPvtModel pvt = variation == null
                    ? specification_.Pvt
                    : inletCorrection.ApplyPvt(specification_.Pvt, variation.HighGravitySolidPvt);
                return pvt.Density(specification_.OperatingRange.MinimumPressure, inletTemperature) * flow;
            }
            if (face == annularDensity_.Length && flow < 0.0)
            {
                return bitInflowDensity * flow;
            }
            int upstream = flow >= 0.0 ? System.Math.Max(0, face - 1) : System.Math.Min(annularDensity_.Length - 1, face);
            return annularDensity_[upstream] * flow;
        }

        private bool UpdateOpenArea(double[] requestedBed, ValidationResult validation)
        {
            double[] updatedArea = new double[requestedBed.Length];
            for (int index = 0; index < requestedBed.Length; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                EquivalentAnnulusResult result = EquivalentAnnulus.Calculate(
                    cell.GeometricAnnularArea,
                    cell.DrillStringOutsideDiameter,
                    requestedBed[index],
                    specification_.Hydraulics.MinimumOpenAnnularAreaFraction);
                validation.Merge(result.Validation);
                if (!result.IsSuccess)
                {
                    return false;
                }
                updatedArea[index] = result.OpenArea;
            }
            double movingBoundaryMass = 0.0;
            for (int index = 0; index < updatedArea.Length; index++)
            {
                if (updatedArea[index] == openAnnularArea_[index])
                {
                    continue;
                }
                double updatedMass = annularDensity_[index] * updatedArea[index] * geometry_.Cells[index].Length;
                movingBoundaryMass += updatedMass - annularMass_[index];
                annularMass_[index] = updatedMass;
            }
            // Bed deposition and erosion move the fluid-domain boundary. Preserve the accepted mud
            // density/PVT state as solid volume is exchanged between bed and suspension, and account
            // for the associated fluid-volume change exactly like a hydraulic-domain remap.
            cumulativeBoundaryMass_ += movingBoundaryMass;
            openAnnularArea_ = updatedArea;
            bedArea_ = (double[])requestedBed.Clone();
            return UpdatePropertiesFromMass(validation);
        }

        /// <summary>
        /// Updates the suspended-solids volume fraction used for annular mixture momentum without changing
        /// conserved mud mass, PVT pressure, or rheology parameters.
        /// </summary>
        public ValidationResult UpdateSuspendedVolumeFraction(IReadOnlyList<double> values)
        {
            ArgumentNullException.ThrowIfNull(values);
            ValidationResult validation = new();
            SetSuspendedVolumeFraction(values, validation);
            return validation;
        }

        private bool SetSuspendedVolumeFraction(IReadOnlyList<double> values, ValidationResult validation)
        {
            if (values.Count != geometry_.Cells.Count || values.Any(value =>
                !ValidationNumbers.IsFinite(value) || value < 0.0 || value > 1.0))
            {
                validation.AddError("HYDRAULIC_SUSPENDED_FRACTION", $"Suspended-cuttings volume fraction must contain {geometry_.Cells.Count} finite values in [0, 1].");
                return false;
            }
            if (specification_.Cuttings == null && values.Any(value => value > 0.0))
            {
                validation.AddError("HYDRAULIC_SUSPENDED_SPECIFICATION", "A cuttings specification is required for nonzero suspended-solids volume fraction.");
                return false;
            }
            suspendedVolumeFraction_ = values.ToArray();
            UpdateMixtureDensity();
            return true;
        }

        private void UpdateMixtureDensity()
        {
            double solidDensity = specification_.Cuttings?.SolidDensity ?? 0.0;
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                double fraction = suspendedVolumeFraction_[index];
                annularMixtureDensity_[index] = fraction == 0.0
                    ? annularDensity_[index]
                    : (1.0 - fraction) * annularDensity_[index] + fraction * solidDensity;
            }
        }

        private bool UpdatePropertiesFromMass(ValidationResult validation)
        {
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                internalDensity_[index] = internalMass_[index] / (cell.InternalArea * cell.Length);
                annularDensity_[index] = annularMass_[index] / (openAnnularArea_[index] * cell.Length);
                double internalTemperature = InternalTemperature(index);
                double annularTemperature = AnnularTemperature(index);
                bool internalValid = TryPressureFromDensityWithBoundaryTolerance(
                    ref internalDensity_[index], internalTemperature, true, index, out internalPressure_[index]);
                bool annularValid = TryPressureFromDensityWithBoundaryTolerance(
                    ref annularDensity_[index], annularTemperature, false, index, out annularPressure_[index]);
                if (internalValid)
                {
                    double correctedMass = internalDensity_[index] * cell.InternalArea * cell.Length;
                    cumulativeBoundaryMass_ += correctedMass - internalMass_[index];
                    internalMass_[index] = correctedMass;
                }
                if (annularValid)
                {
                    double correctedMass = annularDensity_[index] * openAnnularArea_[index] * cell.Length;
                    cumulativeBoundaryMass_ += correctedMass - annularMass_[index];
                    annularMass_[index] = correctedMass;
                }
                if (!internalValid || !annularValid)
                {
                    PressureTemperatureRange range = specification_.OperatingRange;
                    string conduit = !internalValid && !annularValid
                        ? "internal and annular"
                        : !internalValid ? "internal" : "annular";
                    double density = !internalValid ? internalDensity_[index] : annularDensity_[index];
                    double temperature = !internalValid ? internalTemperature : annularTemperature;
                    BulkMudPvtModel pvt = Pvt(!internalValid, index);
                    double minimumDensity = pvt.Density(range.MinimumPressure, temperature);
                    double maximumDensity = pvt.Density(range.MaximumPressure, temperature);
                    validation.AddError(
                        "HYDRAULIC_DENSITY_RANGE",
                        $"Conserved {conduit} mass in cell {index} implies density {density:R} kg/m3 " +
                        $"at {temperature:R} K, outside [{minimumDensity:R}, {maximumDensity:R}] kg/m3 " +
                        $"for the configured PVT pressure range [{range.MinimumPressure:R}, {range.MaximumPressure:R}] Pa.");
                    return false;
                }
            }
            UpdateMixtureDensity();
            return true;
        }

        private bool TryPressureFromDensity(double targetDensity, double temperature,
            bool internalConduit, int index, out double pressure)
        {
            PressureTemperatureRange range = specification_.OperatingRange;
            return Pvt(internalConduit, index).TryPressureFromDensity(
                targetDensity,
                temperature,
                range.MinimumPressure,
                range.MaximumPressure,
                out pressure);
        }

        private bool TryPressureFromDensityWithBoundaryTolerance(ref double targetDensity, double temperature,
            bool internalConduit, int index, out double pressure)
        {
            if (TryPressureFromDensity(targetDensity, temperature, internalConduit, index, out pressure))
            {
                return true;
            }

            PressureTemperatureRange range = specification_.OperatingRange;
            BulkMudPvtModel pvt = Pvt(internalConduit, index);
            double minimumDensity = pvt.Density(range.MinimumPressure, temperature);
            double maximumDensity = pvt.Density(range.MaximumPressure, temperature);
            double tolerance = 5.0e-4 * System.Math.Max(
                1.0,
                System.Math.Max(System.Math.Abs(minimumDensity), System.Math.Abs(maximumDensity)));

            // An open pressure boundary can leave a cell a few parts per ten thousand outside the
            // tabulated PVT envelope through conservative flux round-off. Snap only that small
            // numerical excursion to the corresponding boundary; material violations still fail.
            if (targetDensity < minimumDensity && minimumDensity - targetDensity <= tolerance)
            {
                targetDensity = minimumDensity;
                pressure = range.MinimumPressure;
                return true;
            }
            if (targetDensity > maximumDensity && targetDensity - maximumDensity <= tolerance)
            {
                targetDensity = maximumDensity;
                pressure = range.MaximumPressure;
                return true;
            }

            return false;
        }

        private double CalculateStableTimeStep()
        {
            double stable = double.PositiveInfinity;
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                double internalBulk = Pvt(true, index).BulkModulus(internalPressure_[index], InternalTemperature(index));
                double annularBulk = Pvt(false, index).BulkModulus(annularPressure_[index], AnnularTemperature(index));
                double internalWave = System.Math.Sqrt(internalBulk / internalDensity_[index]);
                double annularWave = System.Math.Sqrt(annularBulk / annularMixtureDensity_[index]);
                double internalVelocity = System.Math.Max(System.Math.Abs(internalFlow_[index]), System.Math.Abs(internalFlow_[index + 1])) /
                    cell.InternalArea;
                double annularVelocity = System.Math.Max(System.Math.Abs(annularFlow_[index]), System.Math.Abs(annularFlow_[index + 1])) /
                    openAnnularArea_[index];
                stable = System.Math.Min(stable, cell.Length / (internalWave + internalVelocity));
                stable = System.Math.Min(stable, cell.Length / (annularWave + annularVelocity));
                if (index == 0)
                {
                    // Both pressure-driven surface faces are only half a cell from the first pressure
                    // centre. Their momentum equations use that half-cell inertance, so the acoustic
                    // CFL limit must use the half length as well.
                    stable = System.Math.Min(stable,
                        0.5 * cell.Length / (internalWave + internalVelocity));
                    stable = System.Math.Min(stable,
                        0.5 * cell.Length / (annularWave + annularVelocity));
                }
            }
            return specification_.Hydraulics.MaximumCourantNumber * stable;
        }

        private double EquivalentHydraulicDiameter(int index)
        {
            HydraulicCellGeometry cell = geometry_.Cells[index];
            double outer = System.Math.Sqrt(cell.DrillStringOutsideDiameter * cell.DrillStringOutsideDiameter +
                4.0 * openAnnularArea_[index] / System.Math.PI);
            return outer - cell.DrillStringOutsideDiameter;
        }

        private ValidationResult ValidateStep(double timeStep, HydraulicTransientInputs inputs)
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0)
            {
                result.AddError("HYDRAULIC_TRANSIENT_TIME_STEP", "Transient hydraulic time step must be finite and positive in s.");
            }
            if (!ValidationNumbers.IsFinite(inputs.InletVolumetricFlowRate) ||
                (inputs.InletVolumetricFlowRate < 0.0 && specification_.FloatValve != null))
            {
                result.AddError("HYDRAULIC_INLET_FLOW", "Transient inlet flow must be finite, and reverse flow is invalid when a float valve is installed.");
            }
            if (!ValidationNumbers.IsFinite(inputs.AnnularOutletPressure) || inputs.AnnularOutletPressure <= 0.0)
            {
                result.AddError("HYDRAULIC_OUTLET_PRESSURE", "Transient annular outlet pressure must be finite, positive, and absolute in Pa.");
            }
            if (inputs.PassiveInletSupplyPressure is double supplyPressure &&
                (!ValidationNumbers.IsFinite(supplyPressure) || supplyPressure <= 0.0))
            {
                result.AddError("HYDRAULIC_PASSIVE_INLET_PRESSURE",
                    "Passive inlet supply pressure must be finite, positive, and absolute in Pa.");
            }
            if (inputs.InletMudPropertyCorrection is MudPropertyCorrection correction)
            {
                if (specification_.MudPropertyVariation == null)
                {
                    result.AddError("MUD_VARIATION_NOT_CONFIGURED", "An inlet mud-property correction requires MudPropertyVariationOptions in the simulation specification.");
                }
                else if (!ValidationNumbers.IsFinite(correction.PvtBlend) ||
                    !ValidationNumbers.IsFinite(correction.LogConsistencyMultiplier) ||
                    !ValidationNumbers.IsFinite(correction.FlowIndexLogitShift) ||
                    !ValidationNumbers.IsFinite(correction.LogYieldStressMultiplier) ||
                    System.Math.Abs(correction.PvtBlend) > specification_.MudPropertyVariation.MaximumAbsolutePvtBlend)
                {
                    result.AddError("MUD_VARIATION_CORRECTION", "The inlet mud-property correction is nonfinite or exceeds the configured HGS/barite blend limit.");
                }
                else if (!correction.IsReference &&
                    specification_.Hydraulics.DynamicsMode != HydraulicDynamicsMode.Transient)
                {
                    result.AddError("MUD_VARIATION_TRANSIENT_REQUIRED",
                        "Transport of time-varying inlet density and rheology requires transient hydraulics.");
                }
            }
            if (inputs.InletFluidTemperature is double inletTemperature &&
                (!ValidationNumbers.IsFinite(inletTemperature) ||
                 inletTemperature < specification_.OperatingRange.MinimumTemperature ||
                 inletTemperature > specification_.OperatingRange.MaximumTemperature))
            {
                result.AddError("MUD_INLET_TEMPERATURE", "The inlet-fluid temperature must be finite and inside the configured operating range in K.");
            }
            ValidateField(inputs.PipeAxialVelocity, false, "HYDRAULIC_AXIAL_WALL_SPEED", result);
            ValidateField(inputs.PipeAngularVelocity, false, "HYDRAULIC_ANGULAR_WALL_SPEED", result);
            ValidateUnitField(inputs.PipeEccentricity, "HYDRAULIC_ECCENTRICITY", result);
            ValidateField(inputs.DepositedBedArea, true, "HYDRAULIC_BED_AREA", result);
            if (inputs.CurrentBitDepth is double bitDepth &&
                (!ValidationNumbers.IsFinite(bitDepth) || bitDepth < 0.0))
            {
                result.AddError("SUB_BIT_BIT_DEPTH", "Current bit depth must be finite and nonnegative in m.");
            }
            if (inputs.CurrentBottomHoleDepth is double bottomHoleDepth &&
                (!ValidationNumbers.IsFinite(bottomHoleDepth) || bottomHoleDepth < (inputs.CurrentBitDepth ?? geometry_.ActiveLength)))
            {
                result.AddError("SUB_BIT_BOTTOM_HOLE_DEPTH", "Current bottom-hole depth must be finite and not shallower than the bit depth.");
            }
            if (inputs.BitAxialVelocity is double bitVelocity && !ValidationNumbers.IsFinite(bitVelocity))
            {
                result.AddError("SUB_BIT_BIT_VELOCITY", "Bit axial velocity must be finite in m/s.");
            }
            if (inputs.SuspendedVolumeFraction != null &&
                (inputs.SuspendedVolumeFraction.Count != geometry_.Cells.Count ||
                 inputs.SuspendedVolumeFraction.Any(value => !ValidationNumbers.IsFinite(value) || value < 0.0 || value > 1.0)))
            {
                result.AddError("HYDRAULIC_SUSPENDED_FRACTION", $"Suspended-cuttings volume fraction must contain {geometry_.Cells.Count} finite values in [0, 1].");
            }
            ValidateUnitField(inputs.PackedCuttingsAreaFraction, "HYDRAULIC_PACKED_CUTTINGS_FRACTION", result);
            ValidateUnitField(inputs.BedObstructionAreaFraction,
                "HYDRAULIC_BED_OBSTRUCTION_FRACTION", result);
            return result;
        }

        private void ValidateField(IReadOnlyList<double>? values, bool nonnegative, string code, ValidationResult result)
        {
            if (values != null && (values.Count != geometry_.Cells.Count || values.Any(value =>
                !ValidationNumbers.IsFinite(value) || (nonnegative && value < 0.0))))
            {
                result.AddError(code, $"The transient field must contain {geometry_.Cells.Count} finite values{(nonnegative ? " that are nonnegative" : string.Empty)}.");
            }
        }

        private void ValidateUnitField(IReadOnlyList<double>? values, string code, ValidationResult result)
        {
            if (values != null && (values.Count != geometry_.Cells.Count || values.Any(value =>
                !ValidationNumbers.IsFinite(value) || value < 0.0 || value > 1.0)))
            {
                result.AddError(code, $"The transient field must contain {geometry_.Cells.Count} finite values in [0, 1].");
            }
        }

        private HydraulicTransientSnapshot CreateSnapshot()
        {
            double bitDrop = internalBitPressure_ - annularBitPressure_;
            double mass = TotalMass();
            SubBitGelPressureSnapshot? subBit = subBitGelPressure_?.Snapshot;
            return new HydraulicTransientSnapshot(
                time_,
                Array.AsReadOnly(geometry_.Cells.Select(cell => cell.CenterMeasuredDepth).ToArray()),
                Array.AsReadOnly((double[])internalPressure_.Clone()),
                Array.AsReadOnly((double[])annularPressure_.Clone()),
                Array.AsReadOnly((double[])internalDensity_.Clone()),
                Array.AsReadOnly((double[])annularDensity_.Clone()),
                Array.AsReadOnly((double[])internalFlow_.Clone()),
                Array.AsReadOnly((double[])annularFlow_.Clone()),
                Array.AsReadOnly((double[])openAnnularArea_.Clone()),
                inletPressure_,
                internalBitPressure_,
                annularBitPressure_,
                bitDrop,
                mass,
                cumulativeBoundaryMass_,
                mass - initialMass_ - cumulativeBoundaryMass_,
                geometry_.ActiveLength,
                Array.AsReadOnly((double[])annularMixtureDensity_.Clone()),
                Array.AsReadOnly((double[])suspendedVolumeFraction_.Clone()),
                subBit?.CellMeasuredDepth,
                subBit?.CellPressure,
                subBit?.GelStrength,
                subBit?.PressureBelowBit ?? double.NaN,
                subBit?.BottomHolePressure ?? double.NaN,
                subBit?.TopExchangeFlowRate ?? 0.0,
                floatValveOpen_,
                floatValvePressureAbove_,
                floatValveOpen_ == true ? floatValvePressureAbove_ : floatValvePressureBelow_,
                floatValveFlowRate_,
                Array.AsReadOnly(Enumerable.Range(0, geometry_.Cells.Count).Select(InternalTemperature).ToArray()),
                heatTransfer_ == null ? null : Array.AsReadOnly(heatTransfer_.PipeTemperature.ToArray()),
                Array.AsReadOnly(Enumerable.Range(0, geometry_.Cells.Count).Select(AnnularTemperature).ToArray()),
                internalLiquidLevelDepth_,
                annularLiquidLevelDepth_,
                internalLiquidVolume_,
                annularLiquidVolume_,
                annulusAutoFillEnabled_,
                cumulativeAnnularAutoFillVolume_,
                Array.AsReadOnly(Enumerable.Range(0, geometry_.Cells.Count)
                    .Select(index => MudCorrection(true, index).PvtBlend).ToArray()),
                Array.AsReadOnly(Enumerable.Range(0, geometry_.Cells.Count)
                    .Select(index => MudCorrection(false, index).PvtBlend).ToArray()),
                Array.AsReadOnly(Enumerable.Range(0, geometry_.Cells.Count)
                    .Select(index => Rheology(true, index, internalPressure_[index], InternalTemperature(index), 1.0).YieldStress).ToArray()),
                Array.AsReadOnly(Enumerable.Range(0, geometry_.Cells.Count)
                    .Select(index => Rheology(false, index, annularPressure_[index], AnnularTemperature(index), 1.0).YieldStress).ToArray()),
                internalFillConfirmation_,
                unresolvedInternalFillVolume_,
                cumulativeInternalFillCorrectionVolume_,
                appliedInletFlowRate_,
                Array.AsReadOnly((double[])packedCuttingsAreaFraction_.Clone()),
                Array.AsReadOnly((double[])bedObstructionAreaFraction_.Clone()),
                Array.AsReadOnly((double[])internalFrictionGradient_.Clone()),
                Array.AsReadOnly((double[])annularFrictionGradient_.Clone()));
        }

        private double TotalMass() => internalMass_.Sum() + annularMass_.Sum();

        private void AdvanceLiquidInventories(
            double timeStep,
            double internalTopFlow,
            double internalBitFlow,
            double annularTopFlow,
            double annularBitFlow,
            bool annulusAutoFill)
        {
            // The reduced hydraulic solver transports volumetric flow. Using one representative
            // density at both ends prevents a steady equal-volume circulation from creating a
            // fictitious inventory loss solely because bottom-hole mud is more compressed.
            double internalInventoryDensity = DensityAtLevel(internalLiquidLevelDepth_, isInternal: true);
            trackedInternalLiquidMass_ += timeStep * internalInventoryDensity *
                (internalTopFlow - internalBitFlow);
            // A non-auto-filled annulus may return fluid at the bell nipple but cannot draw
            // make-up liquid inward from a trip tank or pit through the atmospheric boundary.
            double admittedAnnularTopFlow = annulusAutoFill
                ? annularTopFlow
                : System.Math.Min(annularTopFlow, 0.0);
            double annularInventoryDensity = DensityAtLevel(annularLiquidLevelDepth_, isInternal: false);
            trackedAnnularLiquidMass_ += timeStep * annularInventoryDensity *
                (admittedAnnularTopFlow - annularBitFlow);
        }

        internal static bool IsInternalColumnFull(double liquidLevelDepth, double inletDepth, double lengthTolerance) =>
            liquidLevelDepth <= inletDepth + System.Math.Max(lengthTolerance, 0.25);

        private bool InternalLiquidColumnIsFull() =>
            IsInternalColumnFull(internalLiquidLevelDepth_, InternalTopDepth(), specification_.Grid.LengthTolerance);

        private void ApplyInternalFillConfirmation(
            InternalFillConfirmationMode confirmation,
            bool annulusAutoFill)
        {
            internalFillConfirmation_ = confirmation;
            if (confirmation != InternalFillConfirmationMode.PressureConfirmed ||
                InternalLiquidColumnIsFull())
            {
                return;
            }

            double capacity = MassBelowLevel(InternalTopDepth(), isInternal: true);
            double density = DensityAtLevel(internalLiquidLevelDepth_, isInternal: true);
            double correctionMass = System.Math.Max(0.0, capacity - trackedInternalLiquidMass_);
            trackedInternalLiquidMass_ = capacity;
            cumulativeInternalFillCorrectionVolume_ += correctionMass /
                System.Math.Max(density, 1.0e-12);
            RefreshLiquidLevels(annulusAutoFill, countAutoFill: false);
        }

        private void AdvancePartialInternalFill(
            double timeStep,
            double inletFlow,
            bool annulusAutoFill,
            IReadOnlyList<double> axialWall,
            IReadOnlyList<double> angularWall)
        {
            double density = DensityAtLevel(internalLiquidLevelDepth_, isInternal: true);
            trackedInternalLiquidMass_ += timeStep * density * inletFlow;
            double capacity = MassBelowLevel(InternalTopDepth(), isInternal: true);
            if (internalFillConfirmation_ == InternalFillConfirmationMode.AwaitingPressureConfirmation &&
                trackedInternalLiquidMass_ > capacity)
            {
                unresolvedInternalFillVolume_ += (trackedInternalLiquidMass_ - capacity) /
                    System.Math.Max(density, 1.0e-12);
            }
            RefreshLiquidLevels(annulusAutoFill, countAutoFill: false);

            // Until the free surface reaches the top of the string, the prescribed pump flow
            // first raises the liquid inventory. The float remains pressure-operated: a dense
            // or cold column may develop enough hydrostatic head to open it before the free
            // surface reaches the string inlet.
            Array.Fill(internalFlow_, 0.0);
            Array.Fill(annularFlow_, 0.0);
            inletPressure_ = liquidLevelOptions_.FreeSurfacePressure;
            double projectedPressureAbove = PartialInternalHydrostaticPressure(geometry_.ActiveLength);
            double pressureBelow = subBitGelPressure_?.Snapshot?.PressureBelowBit ?? annularBitPressure_;
            double bitFlow = 0.0;
            if (specification_.FloatValve is FloatValveSpecification floatValve)
            {
                double restrictionDensity = 0.5 * (density + annularDensity_[^1]);
                double availablePressureDrop = System.Math.Max(0.0, projectedPressureAbove - pressureBelow);
                double unitFlowDrop = LocalizedLoss(restrictionDensity, 1.0).Total;
                double bitOnlyFlow = unitFlowDrop > 0.0
                    ? System.Math.Sqrt(availablePressureDrop / unitFlowDrop)
                    : inletFlow;
                double unrestrictedBitFlow = PartialFillGravityFlowCapacity(
                    availablePressureDrop, bitOnlyFlow, axialWall, angularWall);
                FloatValveResult projectedValve = FloatValve.Apply(
                    projectedPressureAbove, pressureBelow, floatValve.PressureTolerance, unrestrictedBitFlow);
                if (projectedValve.IsOpen && projectedValve.VolumetricFlowRate > 0.0)
                {
                    double equilibriumMass = InternalLiquidMassAtBitPressure(
                        pressureBelow, trackedInternalLiquidMass_);
                    double releasableMass = System.Math.Max(0.0,
                        trackedInternalLiquidMass_ - equilibriumMass);
                    bitFlow = System.Math.Min(
                        projectedValve.VolumetricFlowRate,
                        releasableMass / System.Math.Max(timeStep * density, 1.0e-12));
                    trackedInternalLiquidMass_ -= timeStep * density * bitFlow;
                    RefreshLiquidLevels(annulusAutoFill, countAutoFill: false);
                }
            }

            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                double centerDepth = 0.5 * (cell.StartMeasuredDepth + cell.EndMeasuredDepth);
                if (centerDepth >= internalLiquidLevelDepth_)
                {
                    internalPressure_[index] = PartialInternalHydrostaticPressure(centerDepth);
                }
            }
            internalBitPressure_ = PartialInternalHydrostaticPressure(geometry_.ActiveLength);
            if (specification_.FloatValve is FloatValveSpecification finalFloatValve)
            {
                FloatValveResult valve = FloatValve.Apply(
                    internalBitPressure_, pressureBelow, finalFloatValve.PressureTolerance, bitFlow);
                floatValveOpen_ = valve.IsOpen;
                floatValveFlowRate_ = valve.VolumetricFlowRate;
                floatValvePressureAbove_ = valve.PressureAbove;
                floatValvePressureBelow_ = valve.PressureBelow;
                bitFlow = valve.VolumetricFlowRate;
            }
            else
            {
                floatValveOpen_ = true;
                floatValveFlowRate_ = bitFlow;
                floatValvePressureAbove_ = internalBitPressure_;
                floatValvePressureBelow_ = internalBitPressure_;
            }
            for (int face = 1; face < internalFlow_.Length; face++)
            {
                double faceDepth = geometry_.Cells[face - 1].EndMeasuredDepth;
                internalFlow_[face] = faceDepth >= internalLiquidLevelDepth_ ? bitFlow : 0.0;
            }
            Array.Fill(annularFlow_, -bitFlow);
            UpdateFullWellGel(timeStep, axialWall, angularWall);
            time_ += timeStep;
        }

        private double PartialInternalHydrostaticPressure(double measuredDepth)
            => PartialInternalHydrostaticPressure(measuredDepth, internalLiquidLevelDepth_);

        private double PartialInternalHydrostaticPressure(double measuredDepth, double liquidLevelDepth)
        {
            double pressure = liquidLevelOptions_.FreeSurfacePressure;
            double level = liquidLevelDepth;
            if (measuredDepth <= level)
            {
                return pressure;
            }

            if (level < 0.0)
            {
                double end = System.Math.Min(measuredDepth, 0.0);
                if (end > level)
                {
                    pressure += internalDensity_[0] * specification_.Hydraulics.Gravity * (end - level);
                }
            }

            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                double start = System.Math.Max(System.Math.Max(level, 0.0), cell.StartMeasuredDepth);
                double end = System.Math.Min(measuredDepth, cell.EndMeasuredDepth);
                if (end <= start)
                {
                    continue;
                }
                pressure += internalDensity_[index] * specification_.Hydraulics.Gravity *
                    System.Math.Cos(cell.Inclination) * (end - start);
            }
            return pressure;
        }

        private LocalizedPressureDrops LocalizedLoss(double density, double flow) =>
            BitRestriction.PressureDrops(specification_.Hydraulics.BitPressureLossCoefficient,
                specification_.Hydraulics.BhaPressureLossCoefficient, density, flow);

        private double PartialFillGravityFlowCapacity(
            double availablePressureDrop,
            double upperFlow,
            IReadOnlyList<double> axialWall,
            IReadOnlyList<double> angularWall)
        {
            if (availablePressureDrop <= 0.0 || upperFlow <= 0.0)
            {
                return 0.0;
            }

            double PressureLoss(double flow)
            {
                double restrictionDensity = 0.5 *
                    (DensityAtLevel(internalLiquidLevelDepth_, isInternal: true) + annularDensity_[^1]);
                double loss = LocalizedLoss(restrictionDensity, flow).Total;
                for (int index = 0; index < geometry_.Cells.Count; index++)
                {
                    HydraulicCellGeometry cell = geometry_.Cells[index];
                    double wetInternalLength = cell.EndMeasuredDepth -
                        System.Math.Max(cell.StartMeasuredDepth, internalLiquidLevelDepth_);
                    wetInternalLength = System.Math.Clamp(wetInternalLength, 0.0, cell.Length);
                    if (wetInternalLength > 0.0)
                    {
                        HydraulicLossResult internalLoss = EvaluateLoss(
                            HydraulicConduit.CircularPipe,
                            index,
                            cell,
                            flow,
                            PartialInternalHydrostaticPressure(cell.CenterMeasuredDepth),
                            internalDensity_[index],
                            cell.InternalArea,
                            cell.InternalHydraulicDiameter,
                            InternalTemperature(index),
                            axialWall[index],
                            0.0,
                            0.0,
                            specification_.Hydraulics.InternalFrictionMultiplier);
                        loss += System.Math.Abs(internalLoss.PressureGradient) * wetInternalLength;
                    }

                    HydraulicLossResult annularLoss = EvaluateLoss(
                        HydraulicConduit.ConcentricAnnulus,
                        index,
                        cell,
                        -flow,
                        annularPressure_[index],
                        annularMixtureDensity_[index],
                        openAnnularArea_[index],
                        EquivalentHydraulicDiameter(index),
                        AnnularTemperature(index),
                        axialWall[index],
                        0.5 * cell.DrillStringOutsideDiameter * angularWall[index],
                        0.0,
                        specification_.Hydraulics.AnnularFrictionMultiplier);
                    loss += System.Math.Abs(annularLoss.PressureGradient) * cell.Length;
                }
                return loss;
            }

            if (PressureLoss(upperFlow) <= availablePressureDrop)
            {
                return upperFlow;
            }
            double lower = 0.0;
            double upper = upperFlow;
            for (int iteration = 0; iteration < 40; iteration++)
            {
                double middle = 0.5 * (lower + upper);
                if (PressureLoss(middle) <= availablePressureDrop)
                {
                    lower = middle;
                }
                else
                {
                    upper = middle;
                }
            }
            return lower;
        }

        private double InternalLiquidMassAtBitPressure(double targetPressure, double upperMass)
        {
            double lowerMass = 0.0;
            double lowerPressure = PartialInternalHydrostaticPressure(
                geometry_.ActiveLength, LevelFromMass(lowerMass, isInternal: true));
            if (lowerPressure >= targetPressure)
            {
                return lowerMass;
            }
            double upperPressure = PartialInternalHydrostaticPressure(
                geometry_.ActiveLength, LevelFromMass(upperMass, isInternal: true));
            if (upperPressure <= targetPressure)
            {
                return upperMass;
            }
            for (int iteration = 0; iteration < 48; iteration++)
            {
                double middleMass = 0.5 * (lowerMass + upperMass);
                double middlePressure = PartialInternalHydrostaticPressure(
                    geometry_.ActiveLength, LevelFromMass(middleMass, isInternal: true));
                if (middlePressure < targetPressure)
                {
                    lowerMass = middleMass;
                }
                else
                {
                    upperMass = middleMass;
                }
            }
            return upperMass;
        }

        private void RefreshLiquidLevels(bool annulusAutoFill, bool countAutoFill)
        {
            annulusAutoFillEnabled_ = annulusAutoFill;
            double internalCapacity = MassBelowLevel(InternalTopDepth(), isInternal: true);
            double annularCapacity = MassBelowLevel(0.0, isInternal: false);
            trackedInternalLiquidMass_ = System.Math.Clamp(trackedInternalLiquidMass_, 0.0, internalCapacity);
            trackedAnnularLiquidMass_ = System.Math.Clamp(trackedAnnularLiquidMass_, 0.0, annularCapacity);

            if (annulusAutoFill)
            {
                double targetMass = MassBelowLevel(liquidLevelOptions_.AnnulusAutoFillTargetDepth, isInternal: false);
                if (trackedAnnularLiquidMass_ < targetMass)
                {
                    double addedMass = targetMass - trackedAnnularLiquidMass_;
                    if (countAutoFill)
                    {
                        double density = DensityAtLevel(liquidLevelOptions_.AnnulusAutoFillTargetDepth, isInternal: false);
                        cumulativeAnnularAutoFillVolume_ += addedMass / System.Math.Max(density, 1.0e-12);
                    }
                    trackedAnnularLiquidMass_ = targetMass;
                }
            }

            internalLiquidLevelDepth_ = LevelFromMass(trackedInternalLiquidMass_, isInternal: true);
            annularLiquidLevelDepth_ = LevelFromMass(trackedAnnularLiquidMass_, isInternal: false);
            internalLiquidVolume_ = VolumeBelowLevel(internalLiquidLevelDepth_, isInternal: true);
            annularLiquidVolume_ = VolumeBelowLevel(annularLiquidLevelDepth_, isInternal: false);
        }

        private double MassBelowLevel(double levelDepth, bool isInternal)
        {
            double mass = 0.0;
            if (isInternal && levelDepth < 0.0)
            {
                double wetLengthAboveRte = System.Math.Min(-levelDepth, -InternalTopDepth());
                mass += internalDensity_[0] * geometry_.Cells[0].InternalArea * wetLengthAboveRte;
            }
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                double wetLength = cell.EndMeasuredDepth - System.Math.Max(cell.StartMeasuredDepth, levelDepth);
                wetLength = System.Math.Clamp(wetLength, 0.0, cell.Length);
                double area = isInternal ? cell.InternalArea : openAnnularArea_[index];
                double density = isInternal ? internalDensity_[index] : annularDensity_[index];
                mass += density * area * wetLength;
            }
            return mass;
        }

        private double VolumeBelowLevel(double levelDepth, bool isInternal)
        {
            double volume = 0.0;
            if (isInternal && levelDepth < 0.0)
            {
                double wetLengthAboveRte = System.Math.Min(-levelDepth, -InternalTopDepth());
                volume += geometry_.Cells[0].InternalArea * wetLengthAboveRte;
            }
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                double wetLength = cell.EndMeasuredDepth - System.Math.Max(cell.StartMeasuredDepth, levelDepth);
                wetLength = System.Math.Clamp(wetLength, 0.0, cell.Length);
                volume += (isInternal ? cell.InternalArea : openAnnularArea_[index]) * wetLength;
            }
            return volume;
        }

        private double LevelFromMass(double liquidMass, bool isInternal)
        {
            if (liquidMass <= 0.0)
            {
                return geometry_.ActiveLength;
            }
            double topDepth = isInternal ? InternalTopDepth() : 0.0;
            double fullMass = MassBelowLevel(topDepth, isInternal);
            double fullMassTolerance = System.Math.Max(1.0e-9, 1.0e-12 * fullMass);
            if (liquidMass >= fullMass - fullMassTolerance)
            {
                return topDepth;
            }
            double remaining = liquidMass;
            for (int index = geometry_.Cells.Count - 1; index >= 0; index--)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                double area = isInternal ? cell.InternalArea : openAnnularArea_[index];
                double density = isInternal ? internalDensity_[index] : annularDensity_[index];
                double cellMass = density * area * cell.Length;
                if (remaining <= cellMass)
                {
                    return cell.EndMeasuredDepth - remaining / System.Math.Max(density * area, 1.0e-12);
                }
                remaining -= cellMass;
            }
            if (isInternal)
            {
                double massPerLength = internalDensity_[0] * geometry_.Cells[0].InternalArea;
                double wetLengthAboveRte = System.Math.Min(
                    remaining / System.Math.Max(massPerLength, 1.0e-12),
                    -InternalTopDepth());
                return -wetLengthAboveRte;
            }
            return 0.0;
        }

        internal static double InternalInletDepth(double lengthAboveRotaryTable) =>
            -System.Math.Max(0.0, lengthAboveRotaryTable);

        private double InternalTopDepth() =>
            InternalInletDepth(specification_.Initialization.ActiveStringLength - geometry_.ActiveLength);

        private double DensityAtLevel(double levelDepth, bool isInternal)
        {
            int index = geometry_.Cells.Count - 1;
            for (int candidate = 0; candidate < geometry_.Cells.Count; candidate++)
            {
                if (levelDepth <= geometry_.Cells[candidate].EndMeasuredDepth)
                {
                    index = candidate;
                    break;
                }
            }
            return isInternal ? internalDensity_[index] : annularDensity_[index];
        }

        private static double IntegrateRemappedDensity(
            HydraulicGeometry geometry,
            IReadOnlyList<double> density,
            double start,
            double end,
            double oldEnd)
        {
            double result = 0.0;
            double overlapEnd = System.Math.Min(end, oldEnd);
            for (int index = 0; index < geometry.Cells.Count && overlapEnd > start; index++)
            {
                HydraulicCellGeometry cell = geometry.Cells[index];
                double overlap = System.Math.Min(overlapEnd, cell.EndMeasuredDepth) -
                    System.Math.Max(start, cell.StartMeasuredDepth);
                if (overlap > 0.0)
                {
                    result += density[index] * overlap;
                }
            }
            double extensionStart = System.Math.Max(start, oldEnd);
            if (end > extensionStart)
            {
                result += density[^1] * (end - extensionStart);
            }
            return result;
        }

        private static double[] InterpolateFaceField(
            HydraulicGeometry oldGeometry,
            double[] oldValues,
            HydraulicGeometry newGeometry)
        {
            double[] oldDepth = new double[oldGeometry.Cells.Count + 1];
            for (int index = 0; index < oldGeometry.Cells.Count; index++)
            {
                oldDepth[index + 1] = oldGeometry.Cells[index].EndMeasuredDepth;
            }
            double[] result = new double[newGeometry.Cells.Count + 1];
            for (int face = 0; face < result.Length; face++)
            {
                double depth = face == 0 ? 0.0 : newGeometry.Cells[face - 1].EndMeasuredDepth;
                if (depth >= oldDepth[^1])
                {
                    result[face] = oldValues[^1];
                    continue;
                }
                int upper = Array.FindIndex(oldDepth, value => value >= depth);
                if (upper <= 0)
                {
                    result[face] = oldValues[0];
                    continue;
                }
                double fraction = (depth - oldDepth[upper - 1]) / (oldDepth[upper] - oldDepth[upper - 1]);
                result[face] = oldValues[upper - 1] + fraction * (oldValues[upper] - oldValues[upper - 1]);
            }
            return result;
        }

        private static double[] InterpolateCellField(
            HydraulicGeometry oldGeometry,
            IReadOnlyList<double> oldValues,
            HydraulicGeometry newGeometry)
        {
            double[] oldDepth = oldGeometry.Cells.Select(cell => cell.CenterMeasuredDepth).ToArray();
            double[] result = new double[newGeometry.Cells.Count];
            for (int index = 0; index < result.Length; index++)
            {
                double depth = newGeometry.Cells[index].CenterMeasuredDepth;
                if (depth <= oldDepth[0])
                {
                    result[index] = oldValues[0];
                    continue;
                }
                if (depth >= oldDepth[^1])
                {
                    result[index] = oldValues[^1];
                    continue;
                }
                int upper = Array.FindIndex(oldDepth, value => value >= depth);
                double fraction = (depth - oldDepth[upper - 1]) / (oldDepth[upper] - oldDepth[upper - 1]);
                result[index] = oldValues[upper - 1] + fraction * (oldValues[upper] - oldValues[upper - 1]);
            }
            return result;
        }

        private Checkpoint CaptureCheckpoint()
        {
            return new Checkpoint(
                geometry_,
                (double[])internalMass_.Clone(),
                (double[])annularMass_.Clone(),
                (double[])internalPressure_.Clone(),
                (double[])annularPressure_.Clone(),
                (double[])internalDensity_.Clone(),
                (double[])annularDensity_.Clone(),
                (double[])annularMixtureDensity_.Clone(),
                (double[])suspendedVolumeFraction_.Clone(),
                (double[])internalFlow_.Clone(),
                (double[])annularFlow_.Clone(),
                (double[])openAnnularArea_.Clone(),
                (double[])bedArea_.Clone(),
                (double[])packedCuttingsAreaFraction_.Clone(),
                (double[])bedObstructionAreaFraction_.Clone(),
                (double[])internalFrictionGradient_.Clone(),
                (double[])annularFrictionGradient_.Clone(),
                internalMudCoordinateMass_.Select(values => (double[])values.Clone()).ToArray(),
                annularMudCoordinateMass_.Select(values => (double[])values.Clone()).ToArray(),
                (double[])internalGelAge_.Clone(),
                (double[])annularGelAge_.Clone(),
                (double[])internalFastGel_.Clone(),
                (double[])internalSlowGel_.Clone(),
                (double[])annularFastGel_.Clone(),
                (double[])annularSlowGel_.Clone(),
                time_,
                initialMass_,
                cumulativeBoundaryMass_,
                inletPressure_,
                internalBitPressure_,
                annularBitPressure_,
                subBitGelPressure_?.CaptureState(),
                heatTransfer_?.CaptureState(),
                floatValveOpen_,
                floatValvePressureAbove_,
                floatValvePressureBelow_,
                floatValveFlowRate_,
                trackedInternalLiquidMass_,
                trackedAnnularLiquidMass_,
                internalLiquidLevelDepth_,
                annularLiquidLevelDepth_,
                internalLiquidVolume_,
                annularLiquidVolume_,
                annulusAutoFillEnabled_,
                cumulativeAnnularAutoFillVolume_,
                internalFillConfirmation_,
                unresolvedInternalFillVolume_,
                cumulativeInternalFillCorrectionVolume_,
                appliedInletFlowRate_);
        }

        private void Restore(Checkpoint checkpoint)
        {
            geometry_ = checkpoint.Geometry;
            internalMass_ = checkpoint.InternalMass;
            annularMass_ = checkpoint.AnnularMass;
            internalPressure_ = checkpoint.InternalPressure;
            annularPressure_ = checkpoint.AnnularPressure;
            internalDensity_ = checkpoint.InternalDensity;
            annularDensity_ = checkpoint.AnnularDensity;
            annularMixtureDensity_ = checkpoint.AnnularMixtureDensity;
            suspendedVolumeFraction_ = checkpoint.SuspendedVolumeFraction;
            internalFlow_ = checkpoint.InternalFlow;
            annularFlow_ = checkpoint.AnnularFlow;
            openAnnularArea_ = checkpoint.OpenAnnularArea;
            bedArea_ = checkpoint.BedArea;
            packedCuttingsAreaFraction_ = checkpoint.PackedCuttingsAreaFraction;
            bedObstructionAreaFraction_ = checkpoint.BedObstructionAreaFraction;
            internalFrictionGradient_ = checkpoint.InternalFrictionGradient;
            annularFrictionGradient_ = checkpoint.AnnularFrictionGradient;
            internalMudCoordinateMass_ = checkpoint.InternalMudCoordinateMass;
            annularMudCoordinateMass_ = checkpoint.AnnularMudCoordinateMass;
            internalGelAge_ = checkpoint.InternalGelAge;
            annularGelAge_ = checkpoint.AnnularGelAge;
            internalFastGel_ = checkpoint.InternalFastGel;
            internalSlowGel_ = checkpoint.InternalSlowGel;
            annularFastGel_ = checkpoint.AnnularFastGel;
            annularSlowGel_ = checkpoint.AnnularSlowGel;
            time_ = checkpoint.Time;
            initialMass_ = checkpoint.InitialMass;
            cumulativeBoundaryMass_ = checkpoint.CumulativeBoundaryMass;
            inletPressure_ = checkpoint.InletPressure;
            internalBitPressure_ = checkpoint.InternalBitPressure;
            annularBitPressure_ = checkpoint.AnnularBitPressure;
            if (subBitGelPressure_ != null && checkpoint.SubBitGelPressureState != null)
            {
                subBitGelPressure_.RestoreState(checkpoint.SubBitGelPressureState);
            }
            if (heatTransfer_ != null && checkpoint.HeatTransferState != null)
            {
                heatTransfer_.RestoreState(checkpoint.HeatTransferState);
            }
            floatValveOpen_ = checkpoint.FloatValveOpen;
            floatValvePressureAbove_ = checkpoint.FloatValvePressureAbove;
            floatValvePressureBelow_ = checkpoint.FloatValvePressureBelow;
            floatValveFlowRate_ = checkpoint.FloatValveFlowRate;
            trackedInternalLiquidMass_ = checkpoint.TrackedInternalLiquidMass;
            trackedAnnularLiquidMass_ = checkpoint.TrackedAnnularLiquidMass;
            internalLiquidLevelDepth_ = checkpoint.InternalLiquidLevelDepth;
            annularLiquidLevelDepth_ = checkpoint.AnnularLiquidLevelDepth;
            internalLiquidVolume_ = checkpoint.InternalLiquidVolume;
            annularLiquidVolume_ = checkpoint.AnnularLiquidVolume;
            annulusAutoFillEnabled_ = checkpoint.AnnulusAutoFillEnabled;
            cumulativeAnnularAutoFillVolume_ = checkpoint.CumulativeAnnularAutoFillVolume;
            internalFillConfirmation_ = checkpoint.InternalFillConfirmation;
            unresolvedInternalFillVolume_ = checkpoint.UnresolvedInternalFillVolume;
            cumulativeInternalFillCorrectionVolume_ = checkpoint.CumulativeInternalFillCorrectionVolume;
            appliedInletFlowRate_ = checkpoint.AppliedInletFlowRate;
        }

        private static double[] CopyOrZero(IReadOnlyList<double>? values, int count) => values?.ToArray() ?? new double[count];

        private static double[][] CreateCoordinateMass(int count) =>
            Enumerable.Range(0, 4).Select(_ => new double[count]).ToArray();

        private MudPropertyCorrection MudCorrection(bool internalConduit, int index)
        {
            double mass = internalConduit ? internalMass_[index] : annularMass_[index];
            double[][] coordinates = internalConduit ? internalMudCoordinateMass_ : annularMudCoordinateMass_;
            if (mass <= 0.0)
            {
                return MudPropertyCorrection.Reference;
            }
            return new MudPropertyCorrection(
                coordinates[0][index] / mass,
                coordinates[1][index] / mass,
                coordinates[2][index] / mass,
                coordinates[3][index] / mass);
        }

        private BulkMudPvtModel Pvt(bool internalConduit, int index)
        {
            MudPropertyVariationOptions? variation = specification_.MudPropertyVariation;
            return variation == null
                ? specification_.Pvt
                : MudCorrection(internalConduit, index).ApplyPvt(specification_.Pvt, variation.HighGravitySolidPvt);
        }

        private PowerLawProperties Rheology(bool internalConduit, int index, double pressure,
            double temperature, double shearRate)
        {
            double gel = specification_.Hydraulics.FullWellGel == null
                ? 0.0
                : internalConduit
                    ? internalFastGel_[index] + internalSlowGel_[index]
                    : annularFastGel_[index] + annularSlowGel_[index];
            return MudCorrection(internalConduit, index).EvaluateRheology(
                specification_.Rheology, pressure, temperature, shearRate, gel);
        }

        private static double Coordinate(MudPropertyCorrection correction, int coordinate) => coordinate switch
        {
            0 => correction.PvtBlend,
            1 => correction.LogConsistencyMultiplier,
            2 => correction.FlowIndexLogitShift,
            3 => correction.LogYieldStressMultiplier,
            _ => throw new ArgumentOutOfRangeException(nameof(coordinate))
        };

        private double MudCoordinateAtFace(bool internalConduit, int face, double flow,
            MudPropertyCorrection inletCorrection, int coordinate)
        {
            int count = geometry_.Cells.Count;
            if (face == 0 && flow >= 0.0)
            {
                return Coordinate(inletCorrection, coordinate);
            }
            if (face == count && flow < 0.0)
            {
                MudPropertyCorrection bitSource = MudCorrection(!internalConduit, count - 1);
                return Coordinate(bitSource, coordinate);
            }
            int upstream = flow >= 0.0 ? System.Math.Max(0, face - 1) : System.Math.Min(count - 1, face);
            return Coordinate(MudCorrection(internalConduit, upstream), coordinate);
        }

        private void UpdateFullWellGel(double timeStep, IReadOnlyList<double> axialWall,
            IReadOnlyList<double> angularWall)
        {
            FullWellGelOptions? options = specification_.Hydraulics.FullWellGel;
            if (options == null)
            {
                return;
            }
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                double internalFlow = 0.5 * (internalFlow_[index] + internalFlow_[index + 1]);
                double internalRelativeVelocity = internalFlow / cell.InternalArea - axialWall[index];
                double internalShear = 8.0 * System.Math.Abs(internalRelativeVelocity) /
                    System.Math.Max(cell.InternalHydraulicDiameter, 1.0e-12);

                double annularFlow = 0.5 * (annularFlow_[index] + annularFlow_[index + 1]);
                double annularRelativeVelocity = annularFlow / openAnnularArea_[index] - axialWall[index];
                double hydraulicDiameter = System.Math.Max(EquivalentHydraulicDiameter(index), 1.0e-12);
                double tangentialVelocity = 0.5 * cell.DrillStringOutsideDiameter * angularWall[index];
                double annularAxialShear = 6.0 * annularRelativeVelocity / hydraulicDiameter;
                double annularTangentialShear = 2.0 * tangentialVelocity / hydraulicDiameter;
                double annularShear = System.Math.Sqrt(
                    annularAxialShear * annularAxialShear +
                    annularTangentialShear * annularTangentialShear);

                UpdateGelCell(index, true, internalShear, timeStep, options);
                UpdateGelCell(index, false, annularShear, timeStep, options);
            }
        }

        private void UpdateGelCell(int index, bool internalConduit, double shearRate,
            double timeStep, FullWellGelOptions options)
        {
            double[] age = internalConduit ? internalGelAge_ : annularGelAge_;
            double[] fast = internalConduit ? internalFastGel_ : annularFastGel_;
            double[] slow = internalConduit ? internalSlowGel_ : annularSlowGel_;
            if (shearRate <= options.RestShearRateThreshold)
            {
                age[index] += timeStep;
                double pressure = internalConduit ? internalPressure_[index] : annularPressure_[index];
                double temperature = internalConduit ? InternalTemperature(index) : AnnularTemperature(index);
                double baseYield = MudCorrection(internalConduit, index).EvaluateRheology(
                    specification_.Rheology, pressure, temperature, 1.0).YieldStress;
                double totalTarget = GelStrength(age[index], baseYield, options);
                double excessTarget = System.Math.Max(0.0, totalTarget - baseYield);
                fast[index] = System.Math.Max(fast[index], options.FastBreakdownFraction * excessTarget);
                slow[index] = System.Math.Max(slow[index], (1.0 - options.FastBreakdownFraction) * excessTarget);
                return;
            }
            age[index] = 0.0;
            fast[index] *= System.Math.Exp(-timeStep / options.FastBreakdownTime);
            slow[index] *= System.Math.Exp(-timeStep / options.SlowBreakdownTime);
        }

        private static double GelStrength(double age, double baseYield, FullWellGelOptions options)
        {
            double first = System.Math.Max(baseYield, options.FirstGelStrength);
            double second = System.Math.Max(first, options.SecondGelStrength);
            double maximum = System.Math.Max(second, options.MaximumGelStrength);
            if (age <= options.FirstGelTime)
            {
                return baseYield + (first - baseYield) * age / options.FirstGelTime;
            }
            double logarithmic = first + (second - first) *
                System.Math.Log(age / options.FirstGelTime) /
                System.Math.Log(options.SecondGelTime / options.FirstGelTime);
            return System.Math.Min(maximum, logarithmic);
        }

        private double InternalTemperature(int index) => heatTransfer_?.InternalTemperature[index] ?? geometry_.Cells[index].InternalTemperature;

        private double AnnularTemperature(int index) => heatTransfer_?.AnnularTemperature[index] ?? geometry_.Cells[index].AnnularTemperature;

        private sealed record Checkpoint(
            HydraulicGeometry Geometry,
            double[] InternalMass,
            double[] AnnularMass,
            double[] InternalPressure,
            double[] AnnularPressure,
            double[] InternalDensity,
            double[] AnnularDensity,
            double[] AnnularMixtureDensity,
            double[] SuspendedVolumeFraction,
            double[] InternalFlow,
            double[] AnnularFlow,
            double[] OpenAnnularArea,
            double[] BedArea,
            double[] PackedCuttingsAreaFraction,
            double[] BedObstructionAreaFraction,
            double[] InternalFrictionGradient,
            double[] AnnularFrictionGradient,
            double[][] InternalMudCoordinateMass,
            double[][] AnnularMudCoordinateMass,
            double[] InternalGelAge,
            double[] AnnularGelAge,
            double[] InternalFastGel,
            double[] InternalSlowGel,
            double[] AnnularFastGel,
            double[] AnnularSlowGel,
            double Time,
            double InitialMass,
            double CumulativeBoundaryMass,
            double InletPressure,
            double InternalBitPressure,
            double AnnularBitPressure,
            object? SubBitGelPressureState,
            object? HeatTransferState,
            bool? FloatValveOpen,
            double FloatValvePressureAbove,
            double FloatValvePressureBelow,
            double FloatValveFlowRate,
            double TrackedInternalLiquidMass,
            double TrackedAnnularLiquidMass,
            double InternalLiquidLevelDepth,
            double AnnularLiquidLevelDepth,
            double InternalLiquidVolume,
            double AnnularLiquidVolume,
            bool AnnulusAutoFillEnabled,
            double CumulativeAnnularAutoFillVolume,
            InternalFillConfirmationMode InternalFillConfirmation,
            double UnresolvedInternalFillVolume,
            double CumulativeInternalFillCorrectionVolume,
            double AppliedInletFlowRate);
    }
}

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    /// <summary>
    /// Optional reduced transient heat-transfer model. All values are SI: J/(kg K), W/(m K),
    /// kg/m3, W/(m2 K), K, and s.
    /// </summary>
    public sealed record TransientHeatTransferOptions(
        TemperatureProfile GeothermalTemperature,
        double FluidSpecificHeatCapacity,
        double FluidThermalConductivity,
        double SteelDensity,
        double SteelSpecificHeatCapacity,
        double SteelThermalConductivity,
        double InternalFluidToPipeHeatTransferCoefficient,
        double PipeToAnnulusHeatTransferCoefficient,
        double AnnulusToFormationHeatTransferCoefficient,
        double? InletFluidTemperature = null,
        double MaximumCourantNumber = 0.8,
        int MaximumSubsteps = 10000)
    {
        public ValidationResult Validate(double requiredEndMeasuredDepth)
        {
            ValidationResult result = GeothermalTemperature?.Validate(requiredEndMeasuredDepth) ?? new ValidationResult();
            if (GeothermalTemperature == null)
            {
                result.AddError("HEAT_GEOTHERMAL_PROFILE", "A geothermal temperature profile is required for transient heat transfer.");
            }
            if (!Positive(FluidSpecificHeatCapacity) || !Positive(FluidThermalConductivity) ||
                !Positive(SteelDensity) || !Positive(SteelSpecificHeatCapacity) || !Positive(SteelThermalConductivity) ||
                !Nonnegative(InternalFluidToPipeHeatTransferCoefficient) ||
                !Nonnegative(PipeToAnnulusHeatTransferCoefficient) ||
                !Nonnegative(AnnulusToFormationHeatTransferCoefficient))
            {
                result.AddError("HEAT_THERMAL_PROPERTIES", "Heat capacities, conductivities, and steel density must be positive; heat-transfer coefficients must be finite and nonnegative in SI units.");
            }
            if (InletFluidTemperature is double inlet && (!ValidationNumbers.IsFinite(inlet) || inlet <= 0.0))
            {
                result.AddError("HEAT_INLET_TEMPERATURE", "The optional inlet-fluid temperature must be positive and finite in K.");
            }
            if (!ValidationNumbers.IsFinite(MaximumCourantNumber) || MaximumCourantNumber <= 0.0 || MaximumCourantNumber > 1.0 ||
                MaximumSubsteps <= 0)
            {
                result.AddError("HEAT_NUMERICAL_OPTIONS", "The thermal Courant number must be in (0, 1] and the maximum substep count must be positive.");
            }
            return result;
        }

        private static bool Positive(double value) => ValidationNumbers.IsFinite(value) && value > 0.0;
        private static bool Nonnegative(double value) => ValidationNumbers.IsFinite(value) && value >= 0.0;
    }

    /// <summary>
    /// Three-domain finite-volume energy balance for internal mud, drill-string steel, and annular mud.
    /// Axial advection and conduction are retained; the geothermal profile is an imposed radial boundary.
    /// </summary>
    internal sealed class TransientHeatTransferSystem
    {
        private readonly TransientHeatTransferOptions options_;
        private double[] internalTemperature_;
        private double[] pipeTemperature_;
        private double[] annularTemperature_;
        private double inletTemperature_;
        private readonly double reverseAnnularInletTemperature_;

        public TransientHeatTransferSystem(TransientHeatTransferOptions options, HydraulicGeometry geometry)
        {
            options_ = options;
            internalTemperature_ = geometry.Cells.Select(cell => cell.InternalTemperature).ToArray();
            annularTemperature_ = geometry.Cells.Select(cell => cell.AnnularTemperature).ToArray();
            pipeTemperature_ = internalTemperature_.Zip(annularTemperature_, (inside, annulus) => 0.5 * (inside + annulus)).ToArray();
            inletTemperature_ = options.InletFluidTemperature ?? internalTemperature_[0];
            reverseAnnularInletTemperature_ = annularTemperature_[0];
        }

        public IReadOnlyList<double> InternalTemperature => internalTemperature_;
        public IReadOnlyList<double> PipeTemperature => pipeTemperature_;
        public IReadOnlyList<double> AnnularTemperature => annularTemperature_;

        public ValidationResult Advance(
            double timeStep,
            HydraulicGeometry geometry,
            IReadOnlyList<double> internalDensity,
            IReadOnlyList<double> annularDensity,
            IReadOnlyList<double> internalFlow,
            IReadOnlyList<double> annularFlow,
            IReadOnlyList<double> openAnnularArea,
            double? inletFluidTemperature = null)
        {
            ValidationResult validation = new();
            if (inletFluidTemperature is double inlet)
            {
                if (!ValidationNumbers.IsFinite(inlet) || inlet <= 0.0)
                {
                    validation.AddError("HEAT_INLET_TEMPERATURE", "The transient inlet-fluid temperature must be positive and finite in K.");
                    return validation;
                }
                inletTemperature_ = inlet;
            }
            double stableStep = StableTimeStep(geometry, internalDensity, annularDensity, internalFlow, annularFlow, openAnnularArea);
            int substeps = System.Math.Max(1, (int)System.Math.Ceiling(timeStep / stableStep));
            if (substeps > options_.MaximumSubsteps)
            {
                validation.AddError("HEAT_TRANSIENT_SUBSTEPS", "The requested interval exceeds the configured thermal substep limit.");
                return validation;
            }
            double substep = timeStep / substeps;
            for (int step = 0; step < substeps; step++)
            {
                AdvanceSubstep(substep, geometry, internalDensity, annularDensity, internalFlow, annularFlow, openAnnularArea);
                if (internalTemperature_.Any(value => !ValidationNumbers.IsFinite(value) || value <= 0.0) ||
                    pipeTemperature_.Any(value => !ValidationNumbers.IsFinite(value) || value <= 0.0) ||
                    annularTemperature_.Any(value => !ValidationNumbers.IsFinite(value) || value <= 0.0))
                {
                    validation.AddError("HEAT_NONPHYSICAL_TEMPERATURE", "The transient heat balance produced a nonpositive or nonfinite temperature.");
                    return validation;
                }
            }
            return validation;
        }

        public void Remap(HydraulicGeometry oldGeometry, HydraulicGeometry newGeometry)
        {
            internalTemperature_ = RemapField(oldGeometry, internalTemperature_, newGeometry, true);
            annularTemperature_ = RemapField(oldGeometry, annularTemperature_, newGeometry, false);
            pipeTemperature_ = RemapField(oldGeometry, pipeTemperature_, newGeometry, null);
        }

        public object CaptureState() => new State(
            (double[])internalTemperature_.Clone(),
            (double[])pipeTemperature_.Clone(),
            (double[])annularTemperature_.Clone(),
            inletTemperature_);

        public void RestoreState(object state)
        {
            State typed = (State)state;
            internalTemperature_ = typed.InternalTemperature;
            pipeTemperature_ = typed.PipeTemperature;
            annularTemperature_ = typed.AnnularTemperature;
            inletTemperature_ = typed.InletTemperature;
        }

        private void AdvanceSubstep(
            double timeStep,
            HydraulicGeometry geometry,
            IReadOnlyList<double> internalDensity,
            IReadOnlyList<double> annularDensity,
            IReadOnlyList<double> internalFlow,
            IReadOnlyList<double> annularFlow,
            IReadOnlyList<double> openAnnularArea)
        {
            int count = geometry.Cells.Count;
            double[] internalRate = new double[count];
            double[] pipeRate = new double[count];
            double[] annularRate = new double[count];
            double[] internalCapacity = new double[count];
            double[] pipeCapacity = new double[count];
            double[] annularCapacity = new double[count];

            for (int index = 0; index < count; index++)
            {
                HydraulicCellGeometry cell = geometry.Cells[index];
                double steelArea = System.Math.PI * (cell.DrillStringOutsideDiameter * cell.DrillStringOutsideDiameter -
                    cell.DrillStringInsideDiameter * cell.DrillStringInsideDiameter) / 4.0;
                internalCapacity[index] = internalDensity[index] * options_.FluidSpecificHeatCapacity * cell.InternalArea * cell.Length;
                pipeCapacity[index] = options_.SteelDensity * options_.SteelSpecificHeatCapacity * steelArea * cell.Length;
                annularCapacity[index] = annularDensity[index] * options_.FluidSpecificHeatCapacity * openAnnularArea[index] * cell.Length;

                double internalExchange = options_.InternalFluidToPipeHeatTransferCoefficient *
                    System.Math.PI * cell.DrillStringInsideDiameter * cell.Length * (pipeTemperature_[index] - internalTemperature_[index]);
                double outerExchange = options_.PipeToAnnulusHeatTransferCoefficient *
                    System.Math.PI * cell.DrillStringOutsideDiameter * cell.Length * (pipeTemperature_[index] - annularTemperature_[index]);
                double geothermalExchange = options_.AnnulusToFormationHeatTransferCoefficient *
                    System.Math.PI * cell.WellboreInsideDiameter * cell.Length *
                    (options_.GeothermalTemperature.Evaluate(cell.CenterMeasuredDepth) - annularTemperature_[index]);
                internalRate[index] += internalExchange / internalCapacity[index];
                pipeRate[index] += (-internalExchange - outerExchange) / pipeCapacity[index];
                annularRate[index] += (outerExchange + geothermalExchange) / annularCapacity[index];
            }

            AddAdvection(internalRate, internalTemperature_, internalFlow, geometry,
                geometry.Cells.Select(cell => cell.InternalArea).ToArray(), inletTemperature_, annularTemperature_[^1]);
            AddAdvection(annularRate, annularTemperature_, annularFlow, geometry,
                openAnnularArea, reverseAnnularInletTemperature_, internalTemperature_[^1]);
            AddConduction(internalRate, internalTemperature_, internalCapacity, geometry,
                geometry.Cells.Select(cell => cell.InternalArea).ToArray(), options_.FluidThermalConductivity);
            AddConduction(pipeRate, pipeTemperature_, pipeCapacity, geometry,
                geometry.Cells.Select(cell => System.Math.PI * (cell.DrillStringOutsideDiameter * cell.DrillStringOutsideDiameter -
                    cell.DrillStringInsideDiameter * cell.DrillStringInsideDiameter) / 4.0).ToArray(), options_.SteelThermalConductivity);
            AddConduction(annularRate, annularTemperature_, annularCapacity, geometry,
                openAnnularArea, options_.FluidThermalConductivity);

            for (int index = 0; index < count; index++)
            {
                internalTemperature_[index] += timeStep * internalRate[index];
                pipeTemperature_[index] += timeStep * pipeRate[index];
                annularTemperature_[index] += timeStep * annularRate[index];
            }
        }

        private static void AddAdvection(
            double[] rate,
            IReadOnlyList<double> temperature,
            IReadOnlyList<double> flow,
            HydraulicGeometry geometry,
            IReadOnlyList<double> area,
            double topInletTemperature,
            double bottomInletTemperature)
        {
            int count = temperature.Count;
            for (int index = 0; index < count; index++)
            {
                // Temperature is intensive. Hydraulic flow divergence changes the fluid
                // stored in the cell and must not advect a uniform temperature into a gradient.
                double leftTemperature = index == 0 ? topInletTemperature : temperature[index - 1];
                double rightTemperature = index == count - 1 ? bottomInletTemperature : temperature[index + 1];
                double advection = System.Math.Max(0.0, flow[index]) * (leftTemperature - temperature[index]) +
                    System.Math.Max(0.0, -flow[index + 1]) * (rightTemperature - temperature[index]);
                rate[index] += advection / (area[index] * geometry.Cells[index].Length);
            }
        }

        private static void AddConduction(
            double[] rate,
            IReadOnlyList<double> temperature,
            IReadOnlyList<double> capacity,
            HydraulicGeometry geometry,
            IReadOnlyList<double> area,
            double conductivity)
        {
            for (int face = 1; face < temperature.Count; face++)
            {
                double distance = 0.5 * (geometry.Cells[face - 1].Length + geometry.Cells[face].Length);
                double faceArea = 2.0 * area[face - 1] * area[face] / (area[face - 1] + area[face]);
                double power = conductivity * faceArea * (temperature[face - 1] - temperature[face]) / distance;
                rate[face - 1] -= power / capacity[face - 1];
                rate[face] += power / capacity[face];
            }
        }

        private double StableTimeStep(
            HydraulicGeometry geometry,
            IReadOnlyList<double> internalDensity,
            IReadOnlyList<double> annularDensity,
            IReadOnlyList<double> internalFlow,
            IReadOnlyList<double> annularFlow,
            IReadOnlyList<double> openAnnularArea)
        {
            double stable = double.PositiveInfinity;
            for (int index = 0; index < geometry.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry.Cells[index];
                double steelArea = System.Math.PI * (cell.DrillStringOutsideDiameter * cell.DrillStringOutsideDiameter -
                    cell.DrillStringInsideDiameter * cell.DrillStringInsideDiameter) / 4.0;
                double internalCapacity = internalDensity[index] * options_.FluidSpecificHeatCapacity * cell.InternalArea * cell.Length;
                double pipeCapacity = options_.SteelDensity * options_.SteelSpecificHeatCapacity * steelArea * cell.Length;
                double annularCapacity = annularDensity[index] * options_.FluidSpecificHeatCapacity * openAnnularArea[index] * cell.Length;
                double internalExchange = options_.InternalFluidToPipeHeatTransferCoefficient * System.Math.PI * cell.DrillStringInsideDiameter * cell.Length;
                double outerExchange = options_.PipeToAnnulusHeatTransferCoefficient * System.Math.PI * cell.DrillStringOutsideDiameter * cell.Length;
                double geothermalExchange = options_.AnnulusToFormationHeatTransferCoefficient * System.Math.PI * cell.WellboreInsideDiameter * cell.Length;
                stable = System.Math.Min(stable, CapacityStep(internalCapacity, internalExchange));
                stable = System.Math.Min(stable, CapacityStep(pipeCapacity, internalExchange + outerExchange));
                stable = System.Math.Min(stable, CapacityStep(annularCapacity, outerExchange + geothermalExchange));
                stable = System.Math.Min(stable, AdvectionStep(cell.InternalArea * cell.Length, internalFlow[index], internalFlow[index + 1]));
                stable = System.Math.Min(stable, AdvectionStep(openAnnularArea[index] * cell.Length, annularFlow[index], annularFlow[index + 1]));
                stable = System.Math.Min(stable, 0.5 * cell.Length * cell.Length * internalDensity[index] * options_.FluidSpecificHeatCapacity / options_.FluidThermalConductivity);
                stable = System.Math.Min(stable, 0.5 * cell.Length * cell.Length * options_.SteelDensity * options_.SteelSpecificHeatCapacity / options_.SteelThermalConductivity);
                stable = System.Math.Min(stable, 0.5 * cell.Length * cell.Length * annularDensity[index] * options_.FluidSpecificHeatCapacity / options_.FluidThermalConductivity);
            }
            return options_.MaximumCourantNumber * stable;
        }

        private static double CapacityStep(double capacity, double conductance) =>
            conductance > 0.0 ? capacity / conductance : double.PositiveInfinity;

        private static double AdvectionStep(double volume, double leftFlow, double rightFlow)
        {
            double inflow = System.Math.Max(0.0, leftFlow) + System.Math.Max(0.0, -rightFlow);
            return inflow > 0.0 ? volume / inflow : double.PositiveInfinity;
        }

        private static double[] RemapField(
            HydraulicGeometry oldGeometry,
            IReadOnlyList<double> oldValues,
            HydraulicGeometry newGeometry,
            bool? internalFluid)
        {
            double[] result = new double[newGeometry.Cells.Count];
            for (int index = 0; index < result.Length; index++)
            {
                HydraulicCellGeometry cell = newGeometry.Cells[index];
                if (cell.CenterMeasuredDepth > oldGeometry.Cells[^1].EndMeasuredDepth)
                {
                    result[index] = internalFluid switch
                    {
                        true => cell.InternalTemperature,
                        false => cell.AnnularTemperature,
                        _ => 0.5 * (cell.InternalTemperature + cell.AnnularTemperature)
                    };
                    continue;
                }
                int upper = 0;
                while (upper < oldGeometry.Cells.Count && oldGeometry.Cells[upper].CenterMeasuredDepth < cell.CenterMeasuredDepth)
                {
                    upper++;
                }
                if (upper == 0)
                {
                    result[index] = oldValues[0];
                }
                else if (upper == oldGeometry.Cells.Count)
                {
                    result[index] = oldValues[^1];
                }
                else
                {
                    double lowerDepth = oldGeometry.Cells[upper - 1].CenterMeasuredDepth;
                    double upperDepth = oldGeometry.Cells[upper].CenterMeasuredDepth;
                    double fraction = (cell.CenterMeasuredDepth - lowerDepth) / (upperDepth - lowerDepth);
                    result[index] = oldValues[upper - 1] + fraction * (oldValues[upper] - oldValues[upper - 1]);
                }
            }
            return result;
        }

        private sealed record State(double[] InternalTemperature, double[] PipeTemperature,
            double[] AnnularTemperature, double InletTemperature);
    }
}

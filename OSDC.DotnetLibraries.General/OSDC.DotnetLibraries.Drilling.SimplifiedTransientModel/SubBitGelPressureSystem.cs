namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    internal sealed record SubBitGelPressureSnapshot(
        IReadOnlyList<double> CellMeasuredDepth,
        IReadOnlyList<double> CellPressure,
        IReadOnlyList<double> GelStrength,
        double PressureBelowBit,
        double BottomHolePressure,
        double TopExchangeFlowRate);

    /// <summary>
    /// Reduced-order compressible finite-volume model of the closed rat-hole column below an off-bottom bit.
    /// Pressure is stored relative to the hydrostatic column so that viscous/gel resistance attenuates only
    /// the swab/surge disturbance. Positive exchange flow is downward from the annulus into the rat hole.
    /// </summary>
    internal sealed class SubBitGelPressureSystem
    {
        private readonly SubBitGelPressureOptions options_;
        private readonly double[] pressureDisturbance_;
        private readonly double[] gelAge_;
        private readonly double[] fastExcessGel_;
        private readonly double[] slowExcessGel_;
        private SubBitGelPressureSnapshot? snapshot_;

        public SubBitGelPressureSystem(SubBitGelPressureOptions options)
        {
            options_ = options;
            pressureDisturbance_ = new double[options.CellCount];
            gelAge_ = new double[options.CellCount];
            fastExcessGel_ = new double[options.CellCount];
            slowExcessGel_ = new double[options.CellCount];
        }

        public SubBitGelPressureSnapshot? Snapshot => snapshot_;

        public bool Advance(
            double timeStep,
            double bitDepth,
            double bottomHoleDepth,
            double bitAxialVelocity,
            double annularPressureAboveBit,
            double holeDiameter,
            double inclination,
            double temperature,
            double gravity,
            BulkMudPvtModel pvt,
            PowerLawRheologyModel rheology,
            MudPropertyCorrection rheologyCorrection,
            PressureTemperatureRange operatingRange,
            ValidationResult validation)
        {
            double length = bottomHoleDepth - bitDepth;
            if (length <= options_.MinimumModeledClearance)
            {
                Array.Clear(pressureDisturbance_);
                Array.Clear(gelAge_);
                Array.Clear(fastExcessGel_);
                Array.Clear(slowExcessGel_);
                snapshot_ = new SubBitGelPressureSnapshot(
                    Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
                    annularPressureAboveBit, annularPressureAboveBit, 0.0);
                return true;
            }

            int count = options_.CellCount;
            double cellLength = length / count;
            double area = System.Math.PI * holeDiameter * holeDiameter / 4.0;
            double density = pvt.Density(annularPressureAboveBit, temperature);
            double bulkModulus = pvt.BulkModulus(annularPressureAboveBit, temperature);
            double compliance = area * cellLength / bulkModulus;
            PowerLawProperties properties = rheologyCorrection.EvaluateRheology(
                rheology, annularPressureAboveBit, temperature, 1.0);
            double[] flow = new double[count + 1];
            double[] shearRate = new double[count];
            double pistonFlow = area * bitAxialVelocity;
            double unconstrainedIncrement = System.Math.Abs(bulkModulus * bitAxialVelocity * timeStep / cellLength);
            double targetIncrement = 0.005 * (operatingRange.MaximumPressure - operatingRange.MinimumPressure);
            int localSubsteps = System.Math.Max(1, (int)System.Math.Ceiling(unconstrainedIncrement / targetIncrement));
            double localStep = timeStep / localSubsteps;
            for (int local = 0; local < localSubsteps; local++)
            {
                Array.Clear(shearRate);
                flow[0] = FaceFlow(-pressureDisturbance_[0], 0.5 * cellLength, holeDiameter, area,
                    properties, TotalYieldStress(0, properties.YieldStress));
                flow[0] = LimitEqualizingFlow(flow[0], pressureDisturbance_[0], compliance, localStep);
                shearRate[0] = System.Math.Abs(8.0 * flow[0] / (area * holeDiameter));
                for (int face = 1; face < count; face++)
                {
                    double difference = pressureDisturbance_[face - 1] - pressureDisturbance_[face];
                    flow[face] = FaceFlow(difference, cellLength, holeDiameter, area,
                        properties, 0.5 * (TotalYieldStress(face - 1, properties.YieldStress) +
                                           TotalYieldStress(face, properties.YieldStress)));
                    flow[face] = LimitEqualizingFlow(flow[face], difference, 0.5 * compliance, localStep);
                    double localShear = System.Math.Abs(8.0 * flow[face] / (area * holeDiameter));
                    shearRate[face - 1] = System.Math.Max(shearRate[face - 1], localShear);
                    shearRate[face] = System.Math.Max(shearRate[face], localShear);
                }
                flow[^1] = 0.0;
                for (int index = 0; index < count; index++)
                {
                    double source = index == 0 ? pistonFlow : 0.0;
                    pressureDisturbance_[index] += localStep * (flow[index] - flow[index + 1] + source) / compliance;
                    UpdateGel(index, shearRate[index], localStep, properties.YieldStress);
                }
            }

            double hydrostaticGradient = density * gravity * System.Math.Cos(inclination);
            double[] depth = new double[count];
            double[] pressure = new double[count];
            double[] gel = new double[count];
            for (int index = 0; index < count; index++)
            {
                double belowBit = (index + 0.5) * cellLength;
                depth[index] = bitDepth + belowBit;
                pressure[index] = annularPressureAboveBit + hydrostaticGradient * belowBit + pressureDisturbance_[index];
                gel[index] = TotalYieldStress(index, properties.YieldStress);
                if (!ValidationNumbers.IsFinite(pressure[index]) || pressure[index] < operatingRange.MinimumPressure ||
                    pressure[index] > operatingRange.MaximumPressure)
                {
                    validation.AddError("SUB_BIT_PRESSURE_RANGE", "The gelled sub-bit pressure column left the configured PVT operating range.");
                    return false;
                }
            }
            double pressureBelowBit = annularPressureAboveBit + pressureDisturbance_[0];
            double bottomPressure = annularPressureAboveBit + hydrostaticGradient * length + pressureDisturbance_[^1];
            snapshot_ = new SubBitGelPressureSnapshot(
                Array.AsReadOnly(depth), Array.AsReadOnly(pressure), Array.AsReadOnly(gel),
                pressureBelowBit, bottomPressure, flow[0]);
            return true;
        }

        internal object CaptureState() => new Checkpoint(
            (double[])pressureDisturbance_.Clone(), (double[])gelAge_.Clone(),
            (double[])fastExcessGel_.Clone(), (double[])slowExcessGel_.Clone(), snapshot_);

        internal void RestoreState(object state)
        {
            Checkpoint checkpoint = (Checkpoint)state;
            checkpoint.PressureDisturbance.CopyTo(pressureDisturbance_, 0);
            checkpoint.GelAge.CopyTo(gelAge_, 0);
            checkpoint.FastExcessGel.CopyTo(fastExcessGel_, 0);
            checkpoint.SlowExcessGel.CopyTo(slowExcessGel_, 0);
            snapshot_ = checkpoint.Snapshot;
        }

        private double TotalYieldStress(int index, double baseYieldStress) =>
            baseYieldStress + fastExcessGel_[index] + slowExcessGel_[index];

        private void UpdateGel(int index, double shearRate, double timeStep, double baseYieldStress)
        {
            if (shearRate <= options_.RestShearRateThreshold)
            {
                gelAge_[index] += timeStep;
                double target = System.Math.Max(0.0, GelStrength(gelAge_[index], baseYieldStress) - baseYieldStress);
                fastExcessGel_[index] = System.Math.Max(
                    fastExcessGel_[index], options_.FastBreakdownFraction * target);
                slowExcessGel_[index] = System.Math.Max(
                    slowExcessGel_[index], (1.0 - options_.FastBreakdownFraction) * target);
                return;
            }
            gelAge_[index] = 0.0;
            fastExcessGel_[index] *= System.Math.Exp(-timeStep / options_.FastBreakdownTime);
            slowExcessGel_[index] *= System.Math.Exp(-timeStep / options_.SlowBreakdownTime);
        }

        private double GelStrength(double age, double baseYieldStress)
        {
            double first = System.Math.Max(baseYieldStress, options_.FirstGelStrength);
            double second = System.Math.Max(first, options_.SecondGelStrength);
            double maximum = System.Math.Max(second, options_.MaximumGelStrength);
            if (age <= options_.FirstGelTime)
            {
                return baseYieldStress + (first - baseYieldStress) * age / options_.FirstGelTime;
            }
            double logarithmic = first + (second - first) *
                System.Math.Log(age / options_.FirstGelTime) /
                System.Math.Log(options_.SecondGelTime / options_.FirstGelTime);
            return System.Math.Min(maximum, logarithmic);
        }

        private static double FaceFlow(double pressureDifference, double length, double diameter, double area,
            PowerLawProperties properties, double yieldStress)
        {
            double wallStress = System.Math.Abs(pressureDifference) * diameter / (4.0 * length);
            double availableStress = wallStress - yieldStress;
            if (availableStress <= 0.0)
            {
                return 0.0;
            }
            double shearRate = System.Math.Pow(availableStress / properties.ConsistencyIndex, 1.0 / properties.FlowIndex);
            double meanVelocity = shearRate * diameter / 8.0 *
                (4.0 * properties.FlowIndex) / (3.0 * properties.FlowIndex + 1.0);
            return System.Math.CopySign(area * meanVelocity, pressureDifference);
        }

        private static double LimitEqualizingFlow(double flow, double pressureDifference,
            double effectiveCompliance, double timeStep)
        {
            double maximum = 0.8 * effectiveCompliance * System.Math.Abs(pressureDifference) / timeStep;
            return System.Math.CopySign(System.Math.Min(System.Math.Abs(flow), maximum), flow);
        }

        private sealed record Checkpoint(
            double[] PressureDisturbance,
            double[] GelAge,
            double[] FastExcessGel,
            double[] SlowExcessGel,
            SubBitGelPressureSnapshot? Snapshot);
    }
}

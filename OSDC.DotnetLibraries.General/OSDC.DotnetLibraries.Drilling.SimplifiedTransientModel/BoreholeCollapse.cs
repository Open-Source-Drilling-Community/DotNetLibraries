namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

public enum BoreholeCollapseState
{
    Stable,
    UnderbalancedExposure,
    Damaged,
    BreakoutActive,
    LooseFragments,
    Bridged,
    PressureStabilized
}

public sealed record CollapsePressurePoint(double MeasuredDepth, double AbsolutePressure);

public sealed record BoreholeCollapseOptions(
    IReadOnlyList<CollapsePressurePoint> CollapsePressure,
    double IncubationExposure = 5.0,
    double PressureDeficitExponent = 1.5,
    double DamageRate = 0.02,
    double BreakoutDamageIncrement = 0.10,
    double MaximumBreakoutAreaFraction = 0.50,
    double FormationPorosity = 0.20,
    double FragmentPackingFraction = 0.60,
    double FragmentTransportVelocityFraction = 0.25,
    double FragmentSettlingVelocity = 0.15,
    double DepositionTime = 5.0,
    double MobilizationVelocity = 0.50,
    double MobilizationTime = 10.0,
    double BridgingAreaFraction = 0.25,
    double EffectiveBhaInteractionLength = 10.0,
    double MaximumAxialForce = 5.0e5,
    double MaximumTorque = 5.0e4,
    double FragmentCrushingEnergyDensity = 5.0e6)
{
    public ValidationResult Validate(double bottomHoleDepth)
    {
        ValidationResult result = new();
        if (CollapsePressure == null || CollapsePressure.Count < 2 ||
            CollapsePressure.Any(point => !ValidationNumbers.IsFinite(point.MeasuredDepth) ||
                point.MeasuredDepth < 0.0 || point.MeasuredDepth > bottomHoleDepth ||
                !ValidationNumbers.IsFinite(point.AbsolutePressure) || point.AbsolutePressure <= 0.0) ||
            CollapsePressure.Zip(CollapsePressure.Skip(1), (first, second) =>
                second.MeasuredDepth <= first.MeasuredDepth).Any(invalid => invalid))
        {
            result.AddError("COLLAPSE_PRESSURE_PROFILE",
                "Collapse pressure must contain at least two strictly increasing MD points with positive finite absolute pressure in Pa.");
        }
        if (!Nonnegative(IncubationExposure) || !Positive(PressureDeficitExponent) ||
            !Positive(DamageRate) || !Fraction(BreakoutDamageIncrement) ||
            !Fraction(MaximumBreakoutAreaFraction) || !FractionOrZero(FormationPorosity) ||
            !Fraction(FragmentPackingFraction) || !Fraction(FragmentTransportVelocityFraction) ||
            !Nonnegative(FragmentSettlingVelocity) || !Positive(DepositionTime) ||
            !Positive(MobilizationVelocity) || !Positive(MobilizationTime) ||
            !Fraction(BridgingAreaFraction) || BridgingAreaFraction >= 1.0 ||
            !Positive(EffectiveBhaInteractionLength) || !Positive(MaximumAxialForce) ||
            !Positive(MaximumTorque) || !Positive(FragmentCrushingEnergyDensity))
        {
            result.AddError("COLLAPSE_OPTIONS",
                "Collapse damage, fragment transport, obstruction, and mechanical parameters must be finite and physically admissible in SI units.");
        }
        return result;
    }

    private static bool Positive(double value) => ValidationNumbers.IsFinite(value) && value > 0.0;
    private static bool Nonnegative(double value) => ValidationNumbers.IsFinite(value) && value >= 0.0;
    private static bool Fraction(double value) => ValidationNumbers.IsFinite(value) && value > 0.0 && value <= 1.0;
    private static bool FractionOrZero(double value) => ValidationNumbers.IsFinite(value) && value >= 0.0 && value < 1.0;
}

public sealed record BoreholeCollapseSnapshot(
    double Time,
    IReadOnlyList<double> CellMeasuredDepth,
    IReadOnlyList<double> CollapsePressure,
    IReadOnlyList<double> PressureDeficit,
    IReadOnlyList<double> Exposure,
    IReadOnlyList<double> Damage,
    IReadOnlyList<double> BreakoutArea,
    IReadOnlyList<double> EquivalentDiameter,
    IReadOnlyList<double> MinimumClearance,
    IReadOnlyList<double> MobileFragmentSolidArea,
    IReadOnlyList<double> DepositedFragmentSolidArea,
    IReadOnlyList<double> FragmentObstructionArea,
    IReadOnlyList<BoreholeCollapseState> State,
    double CumulativeReleasedRockVolume,
    double CumulativeFragmentOutletVolume,
    double CumulativeCrushedToCuttingsVolume,
    int BreakoutEventCount,
    double AxialForce,
    double Torque);

internal sealed record BoreholeCollapseLoads(double AxialForce, double Torque);

internal sealed record BoreholeCollapseStepResult(
    HydraulicGeometry Geometry,
    IReadOnlyList<double> FragmentObstructionArea,
    IReadOnlyList<double> FineSolidVolumeRate,
    BoreholeCollapseSnapshot Snapshot,
    ValidationResult Validation,
    bool GeometryChanged)
{
    public bool IsSuccess => Validation.IsValid;
}

internal sealed class BoreholeCollapseModel
{
    private readonly BoreholeCollapseOptions options_;
    private HydraulicGeometry geometry_;
    private double[] originalDiameter_;
    private double[] currentDiameter_;
    private double[] collapsePressure_;
    private double[] pressureDeficit_;
    private double[] exposure_;
    private double[] damage_;
    private double[] nextBreakoutDamage_;
    private double[] breakoutArea_;
    private double[] mobileFragmentSolidArea_;
    private double[] depositedFragmentSolidArea_;
    private BoreholeCollapseState[] state_;
    private double cumulativeReleasedRockVolume_;
    private double cumulativeFragmentOutletVolume_;
    private double cumulativeCrushedToCuttingsVolume_;
    private int breakoutEventCount_;
    private double axialForce_;
    private double torque_;
    private double time_;

    public BoreholeCollapseModel(BoreholeCollapseOptions options, HydraulicGeometry geometry, double time)
    {
        options_ = options ?? throw new ArgumentNullException(nameof(options));
        geometry_ = geometry ?? throw new ArgumentNullException(nameof(geometry));
        originalDiameter_ = geometry.Cells.Select(cell => cell.WellboreInsideDiameter).ToArray();
        currentDiameter_ = (double[])originalDiameter_.Clone();
        collapsePressure_ = geometry.Cells.Select(cell => CollapsePressureAt(cell.CenterMeasuredDepth)).ToArray();
        pressureDeficit_ = new double[geometry.Cells.Count];
        exposure_ = new double[geometry.Cells.Count];
        damage_ = new double[geometry.Cells.Count];
        nextBreakoutDamage_ = Enumerable.Repeat(options.BreakoutDamageIncrement, geometry.Cells.Count).ToArray();
        breakoutArea_ = new double[geometry.Cells.Count];
        mobileFragmentSolidArea_ = new double[geometry.Cells.Count];
        depositedFragmentSolidArea_ = new double[geometry.Cells.Count];
        state_ = new BoreholeCollapseState[geometry.Cells.Count];
        time_ = time;
    }

    public BoreholeCollapseSnapshot GetSnapshot() => new(
        time_,
        Array.AsReadOnly(geometry_.Cells.Select(cell => cell.CenterMeasuredDepth).ToArray()),
        Array.AsReadOnly((double[])collapsePressure_.Clone()),
        Array.AsReadOnly((double[])pressureDeficit_.Clone()),
        Array.AsReadOnly((double[])exposure_.Clone()),
        Array.AsReadOnly((double[])damage_.Clone()),
        Array.AsReadOnly((double[])breakoutArea_.Clone()),
        Array.AsReadOnly((double[])currentDiameter_.Clone()),
        Array.AsReadOnly(CalculateMinimumClearance()),
        Array.AsReadOnly((double[])mobileFragmentSolidArea_.Clone()),
        Array.AsReadOnly((double[])depositedFragmentSolidArea_.Clone()),
        Array.AsReadOnly(CalculateObstructionArea()),
        Array.AsReadOnly((BoreholeCollapseState[])state_.Clone()),
        cumulativeReleasedRockVolume_, cumulativeFragmentOutletVolume_,
        cumulativeCrushedToCuttingsVolume_, breakoutEventCount_, axialForce_, torque_);

    public BoreholeCollapseLoads EvaluateLoads(
        double bitMeasuredDepth,
        double bitAxialVelocity,
        double bitAngularVelocity)
    {
        double severity = 0.0;
        double[] obstruction = CalculateObstructionArea();
        for (int index = 0; index < geometry_.Cells.Count; index++)
        {
            HydraulicCellGeometry cell = geometry_.Cells[index];
            if (cell.CenterMeasuredDepth < bitMeasuredDepth - options_.EffectiveBhaInteractionLength ||
                cell.CenterMeasuredDepth > bitMeasuredDepth)
            {
                continue;
            }
            severity = System.Math.Max(severity,
                obstruction[index] / System.Math.Max(cell.GeometricAnnularArea, 1.0e-12));
        }
        double normalized = System.Math.Clamp(severity / options_.BridgingAreaFraction, 0.0, 1.0);
        axialForce_ = bitAxialVelocity == 0.0 ? 0.0 :
            -System.Math.Sign(bitAxialVelocity) * options_.MaximumAxialForce * normalized * normalized;
        torque_ = bitAngularVelocity == 0.0 ? 0.0 :
            -System.Math.Sign(bitAngularVelocity) * options_.MaximumTorque * normalized * normalized;
        return new BoreholeCollapseLoads(axialForce_, torque_);
    }

    public BoreholeCollapseStepResult Advance(
        double timeStep,
        HydraulicGeometry geometry,
        HydraulicTransientSnapshot hydraulics,
        double bitMeasuredDepth,
        IReadOnlyList<double> pipeAxialVelocity,
        IReadOnlyList<double> pipeAngularVelocity,
        bool freezeFragmentTransport = false)
    {
        ValidationResult validation = new();
        if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0 ||
            !ValidationNumbers.IsFinite(bitMeasuredDepth) || bitMeasuredDepth <= 0.0)
        {
            validation.AddError("COLLAPSE_INPUTS", "Collapse time and bit depth must be finite positive SI values.");
            return Failure(validation);
        }
        bool geometryChanged = SynchronizeGeometry(geometry);
        int count = geometry_.Cells.Count;
        if (hydraulics.AnnularCellPressure.Count != count || hydraulics.AnnularFaceFlow.Count != count + 1 ||
            hydraulics.OpenAnnularArea.Count != count || pipeAxialVelocity.Count != count ||
            pipeAngularVelocity.Count != count)
        {
            validation.AddError("COLLAPSE_FIELD_SHAPE",
                "Collapse pressure, flow, and pipe-motion fields must match the hydraulic grid.");
            return Failure(validation);
        }

        double[] fineRate = new double[count];
        for (int index = 0; index < count; index++)
        {
            HydraulicCellGeometry cell = geometry_.Cells[index];
            collapsePressure_[index] = CollapsePressureAt(cell.CenterMeasuredDepth);
            pressureDeficit_[index] = System.Math.Max(0.0,
                collapsePressure_[index] - hydraulics.AnnularCellPressure[index]);
            double deficitRatio = pressureDeficit_[index] / collapsePressure_[index];
            if (deficitRatio > 0.0)
            {
                exposure_[index] += System.Math.Pow(deficitRatio, options_.PressureDeficitExponent) * timeStep;
                state_[index] = BoreholeCollapseState.UnderbalancedExposure;
                if (exposure_[index] >= options_.IncubationExposure)
                {
                    damage_[index] = System.Math.Clamp(damage_[index] +
                        options_.DamageRate * System.Math.Pow(deficitRatio, options_.PressureDeficitExponent) *
                        (1.0 - damage_[index]) * timeStep, 0.0, 1.0);
                    state_[index] = BoreholeCollapseState.Damaged;
                }
            }
            else if (damage_[index] > 0.0 || breakoutArea_[index] > 0.0)
            {
                state_[index] = BoreholeCollapseState.PressureStabilized;
            }

            double maximumBreakoutArea = options_.MaximumBreakoutAreaFraction *
                System.Math.PI * originalDiameter_[index] * originalDiameter_[index] / 4.0;
            while (damage_[index] + 1.0e-12 >= nextBreakoutDamage_[index] &&
                breakoutArea_[index] < maximumBreakoutArea - 1.0e-12)
            {
                double eventArea = System.Math.Min(
                    maximumBreakoutArea * options_.BreakoutDamageIncrement,
                    maximumBreakoutArea - breakoutArea_[index]);
                breakoutArea_[index] += eventArea;
                double releasedRockVolume = eventArea * cell.Length;
                double solidVolume = (1.0 - options_.FormationPorosity) * releasedRockVolume;
                mobileFragmentSolidArea_[index] += solidVolume / cell.Length;
                cumulativeReleasedRockVolume_ += releasedRockVolume;
                nextBreakoutDamage_[index] += options_.BreakoutDamageIncrement;
                breakoutEventCount_++;
                state_[index] = BoreholeCollapseState.BreakoutActive;
                geometryChanged = true;
            }
        }

        if (!freezeFragmentTransport)
        {
            TransportFragments(timeStep, hydraulics);
            CrushFragments(timeStep, pipeAxialVelocity, pipeAngularVelocity, fineRate);
        }
        UpdateStates();
        if (geometryChanged)
        {
            UpdateEquivalentDiameters();
            geometry_ = BuildGeometry(geometry_);
        }
        time_ += timeStep;
        return new BoreholeCollapseStepResult(
            geometry_, Array.AsReadOnly(CalculateObstructionArea()), Array.AsReadOnly(fineRate),
            GetSnapshot(), validation, geometryChanged);
    }

    public void RebaseTime() => time_ = 0.0;

    internal object CaptureState() => new State(
        geometry_, (double[])originalDiameter_.Clone(), (double[])currentDiameter_.Clone(),
        (double[])collapsePressure_.Clone(), (double[])pressureDeficit_.Clone(),
        (double[])exposure_.Clone(), (double[])damage_.Clone(),
        (double[])nextBreakoutDamage_.Clone(), (double[])breakoutArea_.Clone(),
        (double[])mobileFragmentSolidArea_.Clone(), (double[])depositedFragmentSolidArea_.Clone(),
        (BoreholeCollapseState[])state_.Clone(), cumulativeReleasedRockVolume_,
        cumulativeFragmentOutletVolume_, cumulativeCrushedToCuttingsVolume_, breakoutEventCount_,
        axialForce_, torque_, time_);

    internal void RestoreState(object state)
    {
        if (state is not State checkpoint)
        {
            throw new ArgumentException("State checkpoint belongs to a different collapse model.", nameof(state));
        }
        geometry_ = checkpoint.Geometry;
        originalDiameter_ = checkpoint.OriginalDiameter;
        currentDiameter_ = checkpoint.CurrentDiameter;
        collapsePressure_ = checkpoint.CollapsePressure;
        pressureDeficit_ = checkpoint.PressureDeficit;
        exposure_ = checkpoint.Exposure;
        damage_ = checkpoint.Damage;
        nextBreakoutDamage_ = checkpoint.NextBreakoutDamage;
        breakoutArea_ = checkpoint.BreakoutArea;
        mobileFragmentSolidArea_ = checkpoint.MobileFragmentSolidArea;
        depositedFragmentSolidArea_ = checkpoint.DepositedFragmentSolidArea;
        state_ = checkpoint.CollapseState;
        cumulativeReleasedRockVolume_ = checkpoint.ReleasedRockVolume;
        cumulativeFragmentOutletVolume_ = checkpoint.FragmentOutletVolume;
        cumulativeCrushedToCuttingsVolume_ = checkpoint.CrushedToCuttingsVolume;
        breakoutEventCount_ = checkpoint.BreakoutEventCount;
        axialForce_ = checkpoint.AxialForce;
        torque_ = checkpoint.Torque;
        time_ = checkpoint.Time;
    }

    private BoreholeCollapseStepResult Failure(ValidationResult validation) => new(
        geometry_, Array.AsReadOnly(CalculateObstructionArea()),
        Array.AsReadOnly(new double[geometry_.Cells.Count]), GetSnapshot(), validation, false);

    private void TransportFragments(double timeStep, HydraulicTransientSnapshot hydraulics)
    {
        int count = geometry_.Cells.Count;
        double[] mobileDelta = new double[count];
        double[] bedDelta = new double[count];
        for (int index = 0; index < count; index++)
        {
            double fluidVelocity = System.Math.Abs(0.5 *
                (hydraulics.AnnularFaceFlow[index] + hydraulics.AnnularFaceFlow[index + 1])) /
                System.Math.Max(hydraulics.OpenAnnularArea[index], 1.0e-12);
            double transportVelocity = System.Math.Max(0.0,
                options_.FragmentTransportVelocityFraction * fluidVelocity -
                options_.FragmentSettlingVelocity * System.Math.Cos(geometry_.Cells[index].Inclination));
            double transported = System.Math.Min(mobileFragmentSolidArea_[index],
                mobileFragmentSolidArea_[index] * transportVelocity * timeStep /
                geometry_.Cells[index].Length);
            mobileDelta[index] -= transported;
            if (index > 0)
            {
                mobileDelta[index - 1] += transported * geometry_.Cells[index].Length /
                    geometry_.Cells[index - 1].Length;
            }
            else
            {
                cumulativeFragmentOutletVolume_ += transported * geometry_.Cells[index].Length;
            }

            double depositionFraction = System.Math.Clamp(
                timeStep / options_.DepositionTime *
                (1.0 - System.Math.Min(1.0, fluidVelocity / options_.MobilizationVelocity)), 0.0, 1.0);
            double deposited = System.Math.Max(0.0,
                mobileFragmentSolidArea_[index] + mobileDelta[index]) * depositionFraction;
            mobileDelta[index] -= deposited;
            bedDelta[index] += deposited;

            if (fluidVelocity > options_.MobilizationVelocity)
            {
                double mobilized = depositedFragmentSolidArea_[index] * System.Math.Clamp(
                    timeStep / options_.MobilizationTime *
                    (fluidVelocity / options_.MobilizationVelocity - 1.0), 0.0, 1.0);
                bedDelta[index] -= mobilized;
                mobileDelta[index] += mobilized;
            }
        }
        for (int index = 0; index < count; index++)
        {
            mobileFragmentSolidArea_[index] = System.Math.Max(0.0,
                mobileFragmentSolidArea_[index] + mobileDelta[index]);
            depositedFragmentSolidArea_[index] = System.Math.Max(0.0,
                depositedFragmentSolidArea_[index] + bedDelta[index]);
        }
    }

    private void CrushFragments(
        double timeStep,
        IReadOnlyList<double> pipeAxialVelocity,
        IReadOnlyList<double> pipeAngularVelocity,
        double[] fineRate)
    {
        double[] obstruction = CalculateObstructionArea();
        for (int index = 0; index < geometry_.Cells.Count; index++)
        {
            double severity = System.Math.Clamp(obstruction[index] /
                System.Math.Max(options_.BridgingAreaFraction * geometry_.Cells[index].GeometricAnnularArea,
                    1.0e-12), 0.0, 1.0);
            double power = options_.MaximumAxialForce * severity * severity *
                System.Math.Abs(pipeAxialVelocity[index]) +
                options_.MaximumTorque * severity * severity * System.Math.Abs(pipeAngularVelocity[index]);
            double crushedVolume = System.Math.Min(
                depositedFragmentSolidArea_[index] * geometry_.Cells[index].Length,
                power * timeStep / options_.FragmentCrushingEnergyDensity);
            if (crushedVolume <= 0.0) continue;
            depositedFragmentSolidArea_[index] -= crushedVolume / geometry_.Cells[index].Length;
            fineRate[index] = crushedVolume / timeStep;
            cumulativeCrushedToCuttingsVolume_ += crushedVolume;
        }
    }

    private void UpdateStates()
    {
        double[] obstruction = CalculateObstructionArea();
        for (int index = 0; index < state_.Length; index++)
        {
            double fraction = obstruction[index] /
                System.Math.Max(geometry_.Cells[index].GeometricAnnularArea, 1.0e-12);
            if (fraction >= options_.BridgingAreaFraction)
            {
                state_[index] = BoreholeCollapseState.Bridged;
            }
            else if (state_[index] != BoreholeCollapseState.BreakoutActive &&
                (mobileFragmentSolidArea_[index] > 0.0 || depositedFragmentSolidArea_[index] > 0.0))
            {
                state_[index] = BoreholeCollapseState.LooseFragments;
            }
        }
    }

    private double[] CalculateObstructionArea() => depositedFragmentSolidArea_
        .Select(area => area / options_.FragmentPackingFraction).ToArray();

    private double[] CalculateMinimumClearance()
    {
        double[] obstruction = CalculateObstructionArea();
        return geometry_.Cells.Select((cell, index) =>
        {
            double nominal = 0.5 * (currentDiameter_[index] - cell.DrillStringOutsideDiameter);
            double obstructionThickness = obstruction[index] /
                System.Math.Max(System.Math.PI * currentDiameter_[index], 1.0e-12);
            return System.Math.Max(0.0, nominal - obstructionThickness);
        }).ToArray();
    }

    private bool SynchronizeGeometry(HydraulicGeometry geometry)
    {
        if (geometry.Cells.Count == geometry_.Cells.Count && geometry.Cells.Select((cell, index) =>
            System.Math.Abs(cell.StartMeasuredDepth - geometry_.Cells[index].StartMeasuredDepth) <= 1.0e-9 &&
            System.Math.Abs(cell.EndMeasuredDepth - geometry_.Cells[index].EndMeasuredDepth) <= 1.0e-9).All(value => value))
        {
            bool changed = currentDiameter_.Select((diameter, index) =>
                diameter > geometry.Cells[index].WellboreInsideDiameter + 1.0e-12).Any(value => value);
            geometry_ = BuildGeometry(geometry);
            return changed;
        }

        HydraulicGeometry oldGeometry = geometry_;
        double[] oldOriginal = originalDiameter_;
        double[] oldCurrent = currentDiameter_;
        double[] oldExposure = exposure_;
        double[] oldDamage = damage_;
        double[] oldNext = nextBreakoutDamage_;
        double[] oldBreakout = breakoutArea_;
        double[] oldMobile = mobileFragmentSolidArea_;
        double[] oldDeposited = depositedFragmentSolidArea_;
        int count = geometry.Cells.Count;
        originalDiameter_ = geometry.Cells.Select(cell => cell.WellboreInsideDiameter).ToArray();
        currentDiameter_ = (double[])originalDiameter_.Clone();
        collapsePressure_ = new double[count];
        pressureDeficit_ = new double[count];
        exposure_ = new double[count];
        damage_ = new double[count];
        nextBreakoutDamage_ = Enumerable.Repeat(options_.BreakoutDamageIncrement, count).ToArray();
        breakoutArea_ = new double[count];
        mobileFragmentSolidArea_ = new double[count];
        depositedFragmentSolidArea_ = new double[count];
        state_ = new BoreholeCollapseState[count];
        for (int index = 0; index < count; index++)
        {
            HydraulicCellGeometry cell = geometry.Cells[index];
            double overlap = 0.0;
            for (int old = 0; old < oldGeometry.Cells.Count; old++)
            {
                double length = System.Math.Min(cell.EndMeasuredDepth, oldGeometry.Cells[old].EndMeasuredDepth) -
                    System.Math.Max(cell.StartMeasuredDepth, oldGeometry.Cells[old].StartMeasuredDepth);
                if (length <= 0.0) continue;
                overlap += length;
                currentDiameter_[index] += (oldCurrent[old] - originalDiameter_[index]) * length / cell.Length;
                exposure_[index] += oldExposure[old] * length / cell.Length;
                damage_[index] += oldDamage[old] * length / cell.Length;
                nextBreakoutDamage_[index] += (oldNext[old] - options_.BreakoutDamageIncrement) * length / cell.Length;
                breakoutArea_[index] += oldBreakout[old] * length / cell.Length;
                mobileFragmentSolidArea_[index] += oldMobile[old] * length / cell.Length;
                depositedFragmentSolidArea_[index] += oldDeposited[old] * length / cell.Length;
            }
            if (overlap <= 0.0)
            {
                currentDiameter_[index] = originalDiameter_[index];
            }
        }
        UpdateEquivalentDiameters();
        geometry_ = BuildGeometry(geometry);
        return currentDiameter_.Select((diameter, index) =>
            diameter > geometry.Cells[index].WellboreInsideDiameter + 1.0e-12).Any(value => value);
    }

    private void UpdateEquivalentDiameters()
    {
        for (int index = 0; index < currentDiameter_.Length; index++)
        {
            double originalArea = System.Math.PI * originalDiameter_[index] * originalDiameter_[index] / 4.0;
            currentDiameter_[index] = System.Math.Sqrt(4.0 *
                (originalArea + breakoutArea_[index]) / System.Math.PI);
        }
    }

    private HydraulicGeometry BuildGeometry(HydraulicGeometry basis) => new(
        basis.Cells.Select((cell, index) =>
        {
            double diameter = System.Math.Max(cell.WellboreInsideDiameter, currentDiameter_[index]);
            return cell with
            {
                WellboreInsideDiameter = diameter,
                GeometricAnnularArea = System.Math.PI / 4.0 *
                    (diameter * diameter - cell.DrillStringOutsideDiameter * cell.DrillStringOutsideDiameter),
                AnnularHydraulicDiameter = diameter - cell.DrillStringOutsideDiameter
            };
        }));

    private double CollapsePressureAt(double measuredDepth)
    {
        if (measuredDepth <= options_.CollapsePressure[0].MeasuredDepth)
            return options_.CollapsePressure[0].AbsolutePressure;
        if (measuredDepth >= options_.CollapsePressure[^1].MeasuredDepth)
            return options_.CollapsePressure[^1].AbsolutePressure;
        for (int index = 1; index < options_.CollapsePressure.Count; index++)
        {
            CollapsePressurePoint upper = options_.CollapsePressure[index];
            if (measuredDepth > upper.MeasuredDepth) continue;
            CollapsePressurePoint lower = options_.CollapsePressure[index - 1];
            double fraction = (measuredDepth - lower.MeasuredDepth) /
                (upper.MeasuredDepth - lower.MeasuredDepth);
            return lower.AbsolutePressure + fraction * (upper.AbsolutePressure - lower.AbsolutePressure);
        }
        return options_.CollapsePressure[^1].AbsolutePressure;
    }

    private sealed record State(
        HydraulicGeometry Geometry, double[] OriginalDiameter, double[] CurrentDiameter,
        double[] CollapsePressure, double[] PressureDeficit, double[] Exposure, double[] Damage,
        double[] NextBreakoutDamage, double[] BreakoutArea, double[] MobileFragmentSolidArea,
        double[] DepositedFragmentSolidArea, BoreholeCollapseState[] CollapseState,
        double ReleasedRockVolume, double FragmentOutletVolume, double CrushedToCuttingsVolume,
        int BreakoutEventCount, double AxialForce, double Torque, double Time);
}

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

public enum BoreholeWashoutState
{
    Intact,
    Incubating,
    Eroding,
    DiameterLimited
}

public sealed record BoreholeWashoutOptions(
    double EffectiveNozzleArea = 2.5e-4,
    double DischargeCoefficient = 0.95,
    double CriticalJetDynamicPressure = 3.0e6,
    double IncubationExposure = 20.0,
    double Erodibility = 2.0e-6,
    double IntensityExponent = 1.5,
    double DiameterLimitExponent = 1.0,
    double MaximumDiameterIncrease = 0.20,
    double UpwardInfluenceLength = 2.0,
    double DownwardInfluenceLength = 0.5,
    double FormationPorosity = 0.20,
    double MaximumDiameterIncreasePerStep = 5.0e-4)
{
    public ValidationResult Validate()
    {
        ValidationResult result = new();
        if (!Positive(EffectiveNozzleArea) || !Fraction(DischargeCoefficient) ||
            !Positive(CriticalJetDynamicPressure) || !Nonnegative(IncubationExposure) ||
            !Positive(Erodibility) || !Positive(IntensityExponent) ||
            !Positive(DiameterLimitExponent) || !Positive(MaximumDiameterIncrease) ||
            !Positive(UpwardInfluenceLength) || !Positive(DownwardInfluenceLength) ||
            !FractionOrZero(FormationPorosity) || !Positive(MaximumDiameterIncreasePerStep))
        {
            result.AddError("WASHOUT_OPTIONS",
                "Washout nozzle, erosion, influence, porosity, and numerical parameters must be finite and physically admissible in SI units.");
        }
        if (MaximumDiameterIncreasePerStep > MaximumDiameterIncrease)
        {
            result.AddError("WASHOUT_STEP_LIMIT",
                "Maximum washout diameter increase per step cannot exceed the total diameter limit.");
        }
        return result;
    }

    private static bool Positive(double value) => ValidationNumbers.IsFinite(value) && value > 0.0;
    private static bool Nonnegative(double value) => ValidationNumbers.IsFinite(value) && value >= 0.0;
    private static bool Fraction(double value) => ValidationNumbers.IsFinite(value) && value > 0.0 && value <= 1.0;
    private static bool FractionOrZero(double value) => ValidationNumbers.IsFinite(value) && value >= 0.0 && value < 1.0;
}

public sealed record BoreholeWashoutSnapshot(
    double Time,
    IReadOnlyList<double> CellMeasuredDepth,
    IReadOnlyList<double> OriginalDiameter,
    IReadOnlyList<double> CurrentDiameter,
    IReadOnlyList<double> AccumulatedExposure,
    IReadOnlyList<double> ErosionRate,
    IReadOnlyList<BoreholeWashoutState> State,
    double CumulativeRemovedRockVolume,
    double CumulativeGeneratedSolidVolume);

internal sealed record BoreholeWashoutStepResult(
    HydraulicGeometry Geometry,
    IReadOnlyList<double> DistributedSolidVolumeRate,
    BoreholeWashoutSnapshot Snapshot,
    ValidationResult Validation,
    bool GeometryChanged)
{
    public bool IsSuccess => Validation.IsValid;
}

internal sealed class BoreholeWashoutModel
{
    private readonly BoreholeWashoutOptions options_;
    private HydraulicGeometry geometry_;
    private double[] originalDiameter_;
    private double[] currentDiameter_;
    private double[] exposure_;
    private double[] erosionRate_;
    private BoreholeWashoutState[] state_;
    private double cumulativeRemovedRockVolume_;
    private double cumulativeGeneratedSolidVolume_;
    private double time_;

    public BoreholeWashoutModel(BoreholeWashoutOptions options, HydraulicGeometry geometry, double time)
    {
        options_ = options ?? throw new ArgumentNullException(nameof(options));
        geometry_ = geometry ?? throw new ArgumentNullException(nameof(geometry));
        originalDiameter_ = geometry.Cells.Select(cell => cell.WellboreInsideDiameter).ToArray();
        currentDiameter_ = (double[])originalDiameter_.Clone();
        exposure_ = new double[geometry.Cells.Count];
        erosionRate_ = new double[geometry.Cells.Count];
        state_ = new BoreholeWashoutState[geometry.Cells.Count];
        time_ = time;
    }

    public BoreholeWashoutSnapshot GetSnapshot() => new(
        time_,
        Array.AsReadOnly(geometry_.Cells.Select(cell => cell.CenterMeasuredDepth).ToArray()),
        Array.AsReadOnly((double[])originalDiameter_.Clone()),
        Array.AsReadOnly((double[])currentDiameter_.Clone()),
        Array.AsReadOnly((double[])exposure_.Clone()),
        Array.AsReadOnly((double[])erosionRate_.Clone()),
        Array.AsReadOnly((BoreholeWashoutState[])state_.Clone()),
        cumulativeRemovedRockVolume_,
        cumulativeGeneratedSolidVolume_);

    public BoreholeWashoutStepResult Advance(
        double timeStep,
        HydraulicGeometry geometry,
        HydraulicTransientSnapshot hydraulics,
        double bitMeasuredDepth,
        double actualBitFlowRate)
    {
        ValidationResult validation = new();
        if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0 ||
            !ValidationNumbers.IsFinite(bitMeasuredDepth) || bitMeasuredDepth <= 0.0 ||
            !ValidationNumbers.IsFinite(actualBitFlowRate))
        {
            validation.AddError("WASHOUT_INPUTS", "Washout time, bit depth, and actual bit flow must be finite SI values.");
            return new BoreholeWashoutStepResult(geometry_, new double[geometry_.Cells.Count],
                GetSnapshot(), validation, false);
        }
        bool changed = SynchronizeGeometry(geometry);
        if (hydraulics.AnnularCellDensity.Count != geometry_.Cells.Count)
        {
            validation.AddError("WASHOUT_HYDRAULIC_SHAPE", "Washout geometry and hydraulic density fields must match.");
            return new BoreholeWashoutStepResult(geometry_, new double[geometry_.Cells.Count],
                GetSnapshot(), validation, false);
        }

        double flow = System.Math.Abs(actualBitFlowRate);
        double jetVelocity = flow / (options_.DischargeCoefficient * options_.EffectiveNozzleArea);
        double bitDensity = hydraulics.InternalCellDensity[^1];
        double dynamicPressure = 0.5 * bitDensity * jetVelocity * jetVelocity;
        double intensity = System.Math.Pow(
            System.Math.Max(0.0, dynamicPressure / options_.CriticalJetDynamicPressure - 1.0),
            options_.IntensityExponent);
        double[] solidRate = new double[geometry_.Cells.Count];
        for (int index = 0; index < geometry_.Cells.Count; index++)
        {
            HydraulicCellGeometry cell = geometry_.Cells[index];
            double offset = cell.CenterMeasuredDepth - bitMeasuredDepth;
            double length = offset <= 0.0 ? options_.UpwardInfluenceLength : options_.DownwardInfluenceLength;
            double weight = System.Math.Exp(-System.Math.Abs(offset) / length);
            if (System.Math.Abs(offset) > 4.0 * length || intensity <= 0.0)
            {
                erosionRate_[index] = 0.0;
                state_[index] = exposure_[index] > 0.0
                    ? BoreholeWashoutState.Incubating : BoreholeWashoutState.Intact;
                continue;
            }

            exposure_[index] += intensity * weight * timeStep;
            if (exposure_[index] < options_.IncubationExposure)
            {
                erosionRate_[index] = 0.0;
                state_[index] = BoreholeWashoutState.Incubating;
                continue;
            }

            double increase = currentDiameter_[index] - originalDiameter_[index];
            double remaining = System.Math.Clamp(
                1.0 - increase / options_.MaximumDiameterIncrease, 0.0, 1.0);
            double rate = options_.Erodibility * intensity * weight *
                System.Math.Pow(remaining, options_.DiameterLimitExponent);
            double diameterIncrement = System.Math.Min(
                rate * timeStep,
                System.Math.Min(options_.MaximumDiameterIncreasePerStep,
                    options_.MaximumDiameterIncrease - increase));
            if (diameterIncrement <= 0.0)
            {
                erosionRate_[index] = 0.0;
                state_[index] = BoreholeWashoutState.DiameterLimited;
                continue;
            }

            double oldDiameter = currentDiameter_[index];
            currentDiameter_[index] += diameterIncrement;
            erosionRate_[index] = diameterIncrement / timeStep;
            state_[index] = currentDiameter_[index] >=
                originalDiameter_[index] + options_.MaximumDiameterIncrease - 1.0e-12
                ? BoreholeWashoutState.DiameterLimited
                : BoreholeWashoutState.Eroding;
            double removedVolume = System.Math.PI / 4.0 *
                (currentDiameter_[index] * currentDiameter_[index] - oldDiameter * oldDiameter) *
                cell.Length;
            double solidVolume = (1.0 - options_.FormationPorosity) * removedVolume;
            solidRate[index] = solidVolume / timeStep;
            cumulativeRemovedRockVolume_ += removedVolume;
            cumulativeGeneratedSolidVolume_ += solidVolume;
            changed = true;
        }
        time_ += timeStep;
        if (changed)
        {
            geometry_ = BuildGeometry(geometry_);
        }
        return new BoreholeWashoutStepResult(
            geometry_, Array.AsReadOnly(solidRate), GetSnapshot(), validation, changed);
    }

    public void RebaseTime() => time_ = 0.0;
    internal object CaptureState() => new State(
        geometry_, (double[])originalDiameter_.Clone(), (double[])currentDiameter_.Clone(),
        (double[])exposure_.Clone(), (double[])erosionRate_.Clone(),
        (BoreholeWashoutState[])state_.Clone(), cumulativeRemovedRockVolume_,
        cumulativeGeneratedSolidVolume_, time_);

    internal void RestoreState(object state)
    {
        if (state is not State checkpoint)
        {
            throw new ArgumentException("State checkpoint belongs to a different washout model.", nameof(state));
        }
        geometry_ = checkpoint.Geometry;
        originalDiameter_ = checkpoint.OriginalDiameter;
        currentDiameter_ = checkpoint.CurrentDiameter;
        exposure_ = checkpoint.Exposure;
        erosionRate_ = checkpoint.ErosionRate;
        state_ = checkpoint.WashoutState;
        cumulativeRemovedRockVolume_ = checkpoint.RemovedVolume;
        cumulativeGeneratedSolidVolume_ = checkpoint.GeneratedSolidVolume;
        time_ = checkpoint.Time;
    }

    private bool SynchronizeGeometry(HydraulicGeometry geometry)
    {
        if (geometry.Cells.Count == geometry_.Cells.Count &&
            geometry.Cells.Select((cell, index) => System.Math.Abs(
                cell.StartMeasuredDepth - geometry_.Cells[index].StartMeasuredDepth) <= 1.0e-9).All(value => value))
        {
            bool reapplied = geometry.Cells.Select((cell, index) =>
                currentDiameter_[index] > cell.WellboreInsideDiameter + 1.0e-12).Any(value => value);
            geometry_ = BuildGeometry(geometry);
            return reapplied;
        }
        HydraulicGeometry oldGeometry = geometry_;
        double[] oldOriginal = originalDiameter_;
        double[] oldCurrent = currentDiameter_;
        double[] oldExposure = exposure_;
        int count = geometry.Cells.Count;
        originalDiameter_ = geometry.Cells.Select(cell => cell.WellboreInsideDiameter).ToArray();
        currentDiameter_ = new double[count];
        exposure_ = new double[count];
        erosionRate_ = new double[count];
        state_ = new BoreholeWashoutState[count];
        for (int index = 0; index < count; index++)
        {
            HydraulicCellGeometry cell = geometry.Cells[index];
            double overlap = 0.0;
            double diameterLength = 0.0;
            double exposureLength = 0.0;
            for (int old = 0; old < oldGeometry.Cells.Count; old++)
            {
                double length = System.Math.Min(cell.EndMeasuredDepth, oldGeometry.Cells[old].EndMeasuredDepth) -
                    System.Math.Max(cell.StartMeasuredDepth, oldGeometry.Cells[old].StartMeasuredDepth);
                if (length <= 0.0) continue;
                overlap += length;
                diameterLength += oldCurrent[old] * length;
                exposureLength += oldExposure[old] * length;
            }
            currentDiameter_[index] = overlap > 0.0
                ? System.Math.Max(originalDiameter_[index], diameterLength / overlap)
                : originalDiameter_[index];
            exposure_[index] = overlap > 0.0 ? exposureLength / overlap : 0.0;
        }
        geometry_ = BuildGeometry(geometry);
        return currentDiameter_.Select((diameter, index) =>
            diameter > geometry.Cells[index].WellboreInsideDiameter + 1.0e-12).Any(value => value);
    }

    private HydraulicGeometry BuildGeometry(HydraulicGeometry basis)
    {
        HydraulicCellGeometry[] cells = basis.Cells.Select((cell, index) =>
        {
            double diameter = System.Math.Max(cell.WellboreInsideDiameter, currentDiameter_[index]);
            double annularArea = System.Math.PI / 4.0 *
                (diameter * diameter - cell.DrillStringOutsideDiameter * cell.DrillStringOutsideDiameter);
            return cell with
            {
                WellboreInsideDiameter = diameter,
                GeometricAnnularArea = annularArea,
                AnnularHydraulicDiameter = diameter - cell.DrillStringOutsideDiameter
            };
        }).ToArray();
        return new HydraulicGeometry(cells);
    }

    private sealed record State(
        HydraulicGeometry Geometry,
        double[] OriginalDiameter,
        double[] CurrentDiameter,
        double[] Exposure,
        double[] ErosionRate,
        BoreholeWashoutState[] WashoutState,
        double RemovedVolume,
        double GeneratedSolidVolume,
        double Time);
}

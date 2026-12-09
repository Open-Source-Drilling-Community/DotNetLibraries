namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// Rheological models of the DrillingFluid microservice (<c>RheologicalModelsEnum</c>), with the same numeric values.
/// </summary>
public enum RheologicalModelKind
{
    /// <summary>Not set (the microservice spells it <c>Unkown</c>).</summary>
    Unknown = 0,

    /// <summary>Bingham plastic.</summary>
    Bingham = 1,

    /// <summary>Power law.</summary>
    PowerLaw = 2,

    /// <summary>Herschel–Bulkley.</summary>
    HerschelBulkley = 3,

    /// <summary>Quemada.</summary>
    Quemada = 4,

    /// <summary>Robertson–Stiff.</summary>
    RobertsonStiff = 5,
}

/// <summary>
/// One rheological fit as the DrillingFluid microservice stores it (<c>GenericRheologicalModel</c>), with the microservice's
/// property names, at a measured pressure [Pa] and temperature [K]. All values SI.
/// <para>
/// The names are misleading: <c>…ViscosityInfty</c> is the consistency K [Pa·sⁿ] (the plastic viscosity for Bingham) and
/// <c>…ConsistencyIndex</c> is the exponent. <see cref="ToLaw"/> applies the meaning.
/// </para>
/// </summary>
public sealed record RheologicalFitParameters
{
    /// <summary>Which model the fit uses.</summary>
    public RheologicalModelKind Model { get; init; }

    /// <summary>Temperature of the measurements [K].</summary>
    public double Temperature { get; init; }

    /// <summary>Pressure of the measurements [Pa].</summary>
    public double Pressure { get; init; }

    /// <summary>Power law: consistency K [Pa·sⁿ].</summary>
    public double? PowerLawViscosityInfty { get; init; }

    /// <summary>Power law: flow-behaviour index n [-].</summary>
    public double? PowerLawConsistencyIndex { get; init; }

    /// <summary>Bingham: plastic viscosity μp [Pa·s].</summary>
    public double? BinghamViscosityInfty { get; init; }

    /// <summary>Bingham: yield stress τy [Pa].</summary>
    public double? BinghamYieldStress { get; init; }

    /// <summary>Herschel–Bulkley: consistency K [Pa·sⁿ].</summary>
    public double? HerschelBulkleyViscosityInfty { get; init; }

    /// <summary>Herschel–Bulkley: yield stress τy [Pa].</summary>
    public double? HerschelBulkleyYieldStress { get; init; }

    /// <summary>Herschel–Bulkley: flow-behaviour index n [-].</summary>
    public double? HerschelBulkleyConsistencyIndex { get; init; }

    /// <summary>Quemada: viscosity coefficient η∞ [Pa·s].</summary>
    public double? QuemadaViscosityInfty { get; init; }

    /// <summary>Quemada: characteristic shear rate γ̇c [1/s].</summary>
    public double? QuemadaCharacteristicShearRate { get; init; }

    /// <summary>Quemada: exponent p [-].</summary>
    public double? QuemadaConsistencyIndex { get; init; }

    /// <summary>Quemada: χ [-].</summary>
    public double? QuemadaXi { get; init; }

    /// <summary>Robertson–Stiff: yield stress τy [Pa].</summary>
    public double? RobertsonStiffYieldStress { get; init; }

    /// <summary>Robertson–Stiff: characteristic shear rate C [1/s].</summary>
    public double? RobertsonStiffCharacteristicShearRate { get; init; }

    /// <summary>Robertson–Stiff: exponent B [-].</summary>
    public double? RobertsonStiffConsistencyIndex { get; init; }

    /// <summary>
    /// The law of this fit. Throws <see cref="ArgumentException"/> when the model is unknown, a parameter it needs is missing,
    /// or the parameters are invalid (for example a negative yield stress).
    /// </summary>
    public IRheologicalLaw ToLaw()
    {
        try
        {
            return Model switch
            {
                RheologicalModelKind.Bingham => new BinghamPlasticLaw(
                    Required(BinghamYieldStress, nameof(BinghamYieldStress)),
                    Required(BinghamViscosityInfty, nameof(BinghamViscosityInfty))),
                RheologicalModelKind.PowerLaw => new PowerLaw(
                    Required(PowerLawViscosityInfty, nameof(PowerLawViscosityInfty)),
                    Required(PowerLawConsistencyIndex, nameof(PowerLawConsistencyIndex))),
                RheologicalModelKind.HerschelBulkley => new HerschelBulkleyLaw(
                    Required(HerschelBulkleyYieldStress, nameof(HerschelBulkleyYieldStress)),
                    Required(HerschelBulkleyViscosityInfty, nameof(HerschelBulkleyViscosityInfty)),
                    Required(HerschelBulkleyConsistencyIndex, nameof(HerschelBulkleyConsistencyIndex))),
                RheologicalModelKind.Quemada => new QuemadaLaw(
                    Required(QuemadaViscosityInfty, nameof(QuemadaViscosityInfty)),
                    Required(QuemadaCharacteristicShearRate, nameof(QuemadaCharacteristicShearRate)),
                    Required(QuemadaConsistencyIndex, nameof(QuemadaConsistencyIndex)),
                    Required(QuemadaXi, nameof(QuemadaXi))),
                RheologicalModelKind.RobertsonStiff => RobertsonStiffLaw.FromYieldStress(
                    Required(RobertsonStiffYieldStress, nameof(RobertsonStiffYieldStress)),
                    Required(RobertsonStiffCharacteristicShearRate, nameof(RobertsonStiffCharacteristicShearRate)),
                    Required(RobertsonStiffConsistencyIndex, nameof(RobertsonStiffConsistencyIndex))),
                _ => throw new ArgumentException($"The rheological model {Model} cannot be turned into a law."),
            };
        }
        catch (ArgumentException exception) when (exception is not ArgumentNullException)
        {
            throw new ArgumentException(
                $"Invalid {Model} fit at {Pressure} Pa and {Temperature} K: {exception.Message}", exception);
        }
    }

    private static double Required(double? value, string name)
    {
        return value ?? throw new ArgumentException($"{name} is required for this model.", name);
    }
}

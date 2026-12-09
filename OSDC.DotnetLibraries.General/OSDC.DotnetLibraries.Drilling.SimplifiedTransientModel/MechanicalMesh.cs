namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public sealed record MechanicalElement(
        int Index,
        int StartNode,
        int EndNode,
        double StartMaterialCoordinate,
        double EndMaterialCoordinate,
        double OutsideDiameter,
        double InsideDiameter,
        double ContactOutsideDiameter,
        double DistributedMass,
        double DistributedMassMomentOfInertia,
        double AxialRigidity,
        double TorsionalRigidity)
    {
        public double Length => EndMaterialCoordinate - StartMaterialCoordinate;
        public double AxialStiffness => AxialRigidity / Length;
        public double TorsionalStiffness => TorsionalRigidity / Length;
    }

    /// <summary>
    /// Immutable material-coordinate mesh from the top of the active string to the bit.
    /// </summary>
    public sealed class MechanicalMesh
    {
        internal MechanicalMesh(double[] nodeCoordinates, MechanicalElement[] elements, double[] nodalMasses,
            double[] nodalMassMomentsOfInertia, double[] contactRadii)
        {
            NodeCoordinates = Array.AsReadOnly(nodeCoordinates);
            Elements = Array.AsReadOnly(elements);
            NodalMasses = Array.AsReadOnly(nodalMasses);
            NodalMassMomentsOfInertia = Array.AsReadOnly(nodalMassMomentsOfInertia);
            ContactRadii = Array.AsReadOnly(contactRadii);
        }

        public IReadOnlyList<double> NodeCoordinates { get; }
        public IReadOnlyList<MechanicalElement> Elements { get; }
        public IReadOnlyList<double> NodalMasses { get; }
        public IReadOnlyList<double> NodalMassMomentsOfInertia { get; }
        public IReadOnlyList<double> ContactRadii { get; }
        public int NodeCount => NodeCoordinates.Count;
    }

    public sealed record MechanicalMeshBuildResult(MechanicalMesh? Mesh, ValidationResult Validation)
    {
        public bool IsSuccess => Mesh != null && Validation.IsValid;
    }

    public static class MechanicalMeshBuilder
    {
        public static MechanicalMeshBuildResult Build(
            SimulationSpecification specification,
            IEnumerable<double>? requiredNodeCoordinates = null)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ValidationResult validation = SimulationValidator.Validate(specification);
            if (!validation.IsValid)
            {
                return new MechanicalMeshBuildResult(null, validation);
            }

            List<double> nodes = new() { 0.0 };
            foreach (DrillStringSection section in specification.DrillStringSections)
            {
                double length = section.EndLength - section.StartLength;
                int minimumCount = (int)System.Math.Ceiling(length / specification.Grid.MaximumCellLength);
                int maximumCount = (int)System.Math.Floor(length / specification.Grid.MinimumCellLength);
                if (maximumCount < minimumCount || maximumCount < 1)
                {
                    validation.AddError("MECHANICAL_MESH_SECTION", $"Drill-string interval [{section.StartLength:R}, {section.EndLength:R}] m cannot be meshed within the configured cell limits.");
                    return new MechanicalMeshBuildResult(null, validation);
                }
                int preferredCount = (int)System.Math.Round(length / specification.Grid.NominalCellLength, MidpointRounding.AwayFromZero);
                int count = System.Math.Clamp(System.Math.Max(1, preferredCount), minimumCount, maximumCount);
                for (int index = 1; index <= count; index++)
                {
                    nodes.Add(section.StartLength + length * index / count);
                }
            }
            if (requiredNodeCoordinates != null)
            {
                foreach (double coordinate in requiredNodeCoordinates)
                {
                    if (!ValidationNumbers.IsFinite(coordinate) || coordinate <= 0.0 ||
                        coordinate >= specification.Initialization.ActiveStringLength)
                    {
                        validation.AddError("MECHANICAL_MESH_REQUIRED_NODE",
                            "Required mechanical nodes must be finite internal material coordinates in m.");
                        return new MechanicalMeshBuildResult(null, validation);
                    }
                    if (!nodes.Any(node => System.Math.Abs(node - coordinate) <= specification.Grid.LengthTolerance))
                    {
                        nodes.Add(coordinate);
                    }
                }
                nodes.Sort();
            }

            MechanicalElement[] elements = new MechanicalElement[nodes.Count - 1];
            double[] masses = new double[nodes.Count];
            double[] inertias = new double[nodes.Count];
            double[] radiusSums = new double[nodes.Count];
            double[] radiusWeights = new double[nodes.Count];
            int sectionIndex = 0;
            for (int index = 0; index < elements.Length; index++)
            {
                double start = nodes[index];
                double end = nodes[index + 1];
                double center = 0.5 * (start + end);
                while (sectionIndex + 1 < specification.DrillStringSections.Count &&
                    center >= specification.DrillStringSections[sectionIndex].EndLength)
                {
                    sectionIndex++;
                }
                DrillStringSection section = specification.DrillStringSections[sectionIndex];
                double area = System.Math.PI * (section.OutsideDiameter * section.OutsideDiameter - section.InsideDiameter * section.InsideDiameter) / 4.0;
                double polarAreaMoment = System.Math.PI * (System.Math.Pow(section.OutsideDiameter, 4) - System.Math.Pow(section.InsideDiameter, 4)) / 32.0;
                MechanicalElement element = new(
                    index,
                    index,
                    index + 1,
                    start,
                    end,
                    section.OutsideDiameter,
                    section.InsideDiameter,
                    section.ContactOutsideDiameter,
                    section.DistributedMass,
                    section.DistributedMassMomentOfInertia,
                    section.YoungModulus * area,
                    section.ShearModulus * polarAreaMoment);
                elements[index] = element;

                double halfMass = 0.5 * element.DistributedMass * element.Length;
                double halfInertia = 0.5 * element.DistributedMassMomentOfInertia * element.Length;
                masses[index] += halfMass;
                masses[index + 1] += halfMass;
                inertias[index] += halfInertia;
                inertias[index + 1] += halfInertia;
                double radius = 0.5 * element.ContactOutsideDiameter;
                radiusSums[index] += radius * element.Length;
                radiusSums[index + 1] += radius * element.Length;
                radiusWeights[index] += element.Length;
                radiusWeights[index + 1] += element.Length;
            }

            double[] radii = radiusSums.Select((sum, index) => sum / radiusWeights[index]).ToArray();
            return new MechanicalMeshBuildResult(
                new MechanicalMesh(nodes.ToArray(), elements, masses, inertias, radii),
                validation);
        }
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace OSDC.DotnetLibraries.Drilling.StiffBha;

/// <summary>
/// A local diameter that can touch the hole wall (stabilizer blade, wear band, ...) at a position inside a component.
/// All quantities are SI (metres).
/// </summary>
public sealed class ContactRing
{
    public string Name { get; set; } = "";

    /// <summary>Distance from the bottom (bit side) end of the component to the ring, m.</summary>
    public double DistanceFromBottom { get; set; }

    /// <summary>Outer (gauge) diameter of the ring, m.</summary>
    public double Diameter { get; set; }
}

/// <summary>One prismatic component of the string. All quantities are SI.</summary>
public sealed class BhaComponent
{
    public string Name { get; set; } = "";

    /// <summary>Length, m.</summary>
    public double Length { get; set; }

    /// <summary>Body outer diameter, m.</summary>
    public double OuterDiameter { get; set; }

    /// <summary>Body inner diameter, m (flow bore).</summary>
    public double InnerDiameter { get; set; }

    /// <summary>Mass per unit length in air, kg/m (includes connections, internal parts and so on).</summary>
    public double MassPerLength { get; set; }

    /// <summary>Optional stabilizer blades, wear bands... that can contact the wall.</summary>
    public List<ContactRing> ContactRings { get; set; } = new();

    /// <summary>Second moment of area of the steel section, m^4.</summary>
    [JsonIgnore]
    public double SecondMomentOfArea => Math.PI / 64.0 * (Math.Pow(OuterDiameter, 4) - Math.Pow(InnerDiameter, 4));
}

/// <summary>
/// Description of a string from the bit upward. The first component is the bit.
/// </summary>
public sealed class BhaDescription
{
    public string Name { get; set; } = "";

    /// <summary>Free text: origin, anonymization and assumptions.</summary>
    public string Notes { get; set; } = "";

    /// <summary>Bit (gauge) diameter, m.</summary>
    public double BitDiameter { get; set; }

    /// <summary>Components, ordered from the bit toward the surface.</summary>
    public List<BhaComponent> Components { get; set; } = new();

    [JsonIgnore]
    public double TotalLength => Components.Sum(c => c.Length);

    [JsonIgnore]
    public double TotalMassInAir => Components.Sum(c => c.Length * c.MassPerLength);

    /// <summary>Distance from the bit to the bottom end of component <paramref name="index"/>.</summary>
    public double DistanceFromBitToBottomOf(int index)
    {
        double s = 0;
        for (int i = 0; i < index; i++) s += Components[i].Length;
        return s;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static BhaDescription FromJson(string json) =>
        JsonSerializer.Deserialize<BhaDescription>(json, JsonOptions) ?? throw new InvalidDataException("Empty BHA description");

    public static BhaDescription FromFile(string path) => FromJson(File.ReadAllText(path));

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Returns the first components covering at most <paramref name="length"/> m from the bit (the last one is truncated).</summary>
    public BhaDescription Truncated(double length)
    {
        var copy = new BhaDescription { Name = Name, Notes = Notes, BitDiameter = BitDiameter };
        double s = 0;
        foreach (var c in Components)
        {
            if (s >= length - 1e-9) break;
            double l = Math.Min(c.Length, length - s);
            copy.Components.Add(new BhaComponent
            {
                Name = c.Name, Length = l, OuterDiameter = c.OuterDiameter, InnerDiameter = c.InnerDiameter,
                MassPerLength = c.MassPerLength,
                ContactRings = c.ContactRings.Where(r => r.DistanceFromBottom <= l + 1e-9)
                    .Select(r => new ContactRing { Name = r.Name, DistanceFromBottom = r.DistanceFromBottom, Diameter = r.Diameter }).ToList(),
            });
            s += l;
        }
        return copy;
    }
}

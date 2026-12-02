namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    /// <summary>
    /// Severity of a model validation issue.
    /// </summary>
    public enum ValidationSeverity
    {
        Warning,
        Error
    }

    /// <summary>
    /// A stable, position-independent validation diagnostic.
    /// </summary>
    public sealed record ValidationIssue(string Code, string Message, ValidationSeverity Severity);

    /// <summary>
    /// Validation diagnostics returned without throwing for expected input errors.
    /// </summary>
    public sealed class ValidationResult
    {
        private readonly List<ValidationIssue> issues_ = new();

        public IReadOnlyList<ValidationIssue> Issues => issues_;

        public bool IsValid => issues_.All(issue => issue.Severity != ValidationSeverity.Error);

        public void AddError(string code, string message)
        {
            issues_.Add(new ValidationIssue(code, message, ValidationSeverity.Error));
        }

        public void AddWarning(string code, string message)
        {
            issues_.Add(new ValidationIssue(code, message, ValidationSeverity.Warning));
        }

        public void Merge(ValidationResult other)
        {
            ArgumentNullException.ThrowIfNull(other);
            issues_.AddRange(other.issues_);
        }
    }

    internal static class ValidationNumbers
    {
        public static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}

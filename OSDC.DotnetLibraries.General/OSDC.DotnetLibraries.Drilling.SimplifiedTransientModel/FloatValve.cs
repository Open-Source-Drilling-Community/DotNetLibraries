namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public sealed record FloatValveResult(
        bool IsOpen,
        double VolumetricFlowRate,
        double PressureAbove,
        double PressureBelow);

    /// <summary>
    /// Passive check-valve complementarity lumped into the bit boundary without conflating the
    /// pressure immediately below the float with the pressure downstream of the bit nozzles.
    /// </summary>
    public static class FloatValve
    {
        public static FloatValveResult Apply(
            double pressureAbove,
            double bitDownstreamPressure,
            double pressureTolerance,
            double unconstrainedFlowRate)
        {
            if (!ValidationNumbers.IsFinite(pressureAbove) || pressureAbove <= 0.0 ||
                !ValidationNumbers.IsFinite(bitDownstreamPressure) || bitDownstreamPressure <= 0.0 ||
                !ValidationNumbers.IsFinite(pressureTolerance) || pressureTolerance < 0.0 ||
                !ValidationNumbers.IsFinite(unconstrainedFlowRate))
            {
                throw new ArgumentOutOfRangeException(nameof(pressureAbove), "Float-valve inputs must be finite, positive absolute pressures and a nonnegative tolerance.");
            }

            bool reversePressure = bitDownstreamPressure > pressureAbove + pressureTolerance;
            double flow = reversePressure ? 0.0 : System.Math.Max(0.0, unconstrainedFlowRate);
            bool isOpen = !reversePressure;
            // The reduced float is ideal while open, so the bit-nozzle drop starts below the valve.
            // When closed, the short trapped volume below the float equilibrates through the nozzles.
            double pressureImmediatelyBelow = isOpen ? pressureAbove : bitDownstreamPressure;
            return new FloatValveResult(isOpen, flow, pressureAbove, pressureImmediatelyBelow);
        }
    }
}

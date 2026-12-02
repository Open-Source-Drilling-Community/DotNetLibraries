namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class TemperatureProfileTests
    {
        [Test]
        public void FixedProfileInterpolatesInKelvins()
        {
            TemperatureProfile profile = new(new[]
            {
                new TemperaturePoint(0.0, 290.0),
                new TemperaturePoint(1000.0, 350.0)
            });

            Assert.That(profile.Evaluate(250.0), Is.EqualTo(305.0).Within(1.0e-12));
            Assert.That(profile.Validate(1000.0).IsValid, Is.True);
        }

        [Test]
        public void FixedProfileRejectsNonmonotonicDepths()
        {
            TemperatureProfile profile = new(new[]
            {
                new TemperaturePoint(0.0, 290.0),
                new TemperaturePoint(0.0, 300.0)
            });

            Assert.That(profile.Validate(0.0).IsValid, Is.False);
        }
    }
}

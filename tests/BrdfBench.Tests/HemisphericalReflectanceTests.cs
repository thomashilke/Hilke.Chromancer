using System;
using System.IO;
using Hilke.Chromancer.BrdfBench;
using Xunit;

namespace Hilke.Chromancer.BrdfBench.Tests;

public class HemisphericalReflectanceTests
{
    private const int SamplesPerChannel =
        MerlBrdf.ThetaHalfSamples * MerlBrdf.ThetaDiffSamples * MerlBrdf.PhiDiffSamples;

    private const double RedScale = 1.0 / 1500.0;
    private const double GreenScale = 1.15 / 1500.0;
    private const double BlueScale = 1.66 / 1500.0;

    // Sum_{thetaO in ViewElevationsDeg} Sum_{dPhi in AzimuthDeltasDeg} cos(thetaO)*sin(thetaO)*dThetaO*dPhi,
    // with dThetaO = 5deg and dPhi = 30deg in radians -- computed directly from
    // BrdfSampleSet's 17x12 grid during planning. Close to but slightly under pi since the
    // grid only covers thetaO in [5deg, 85deg], not the full [0deg, 90deg].
    private const double ExpectedTotalWeight = 3.1336137364448566;

    private static string WriteUniformFixture(double c)
    {
        var path = Path.Combine(Path.GetTempPath(), $"merl-fixture-{Guid.NewGuid():N}.binary");
        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(MerlBrdf.ThetaHalfSamples);
            writer.Write(MerlBrdf.ThetaDiffSamples);
            writer.Write(MerlBrdf.PhiDiffSamples);

            for (var channel = 0; channel < 3; channel++)
            {
                var raw = channel switch
                {
                    0 => c / RedScale,
                    1 => c / GreenScale,
                    _ => c / BlueScale,
                };
                for (var index = 0; index < SamplesPerChannel; index++)
                    writer.Write(raw);
            }
        }

        return path;
    }

    [Fact]
    public void Estimate_UniformFixture_ReturnsThatConstantTimesTheQuadratureWeight()
    {
        const double c = 0.4;
        var path = WriteUniformFixture(c);

        try
        {
            var merl = MerlBrdf.Load(path);
            var (r, g, b) = HemisphericalReflectance.Estimate(merl);

            Assert.Equal(c * ExpectedTotalWeight, r, 9);
            Assert.Equal(c * ExpectedTotalWeight, g, 9);
            Assert.Equal(c * ExpectedTotalWeight, b, 9);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

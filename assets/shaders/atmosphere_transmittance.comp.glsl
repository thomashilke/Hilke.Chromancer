#version 460 core

// GPU compute reimplementation of Spectral.TransmittanceLut.Build /
// Spectral.AtmosphereRayMarch.IntegrateOpticalDepthOnly, driven by Rendering.AtmosphereGpuBaker
// -- see that type's doc comment for why this exists (the CPU version alone takes seconds;
// this dispatch takes milliseconds). Fills a HEIGHT_SAMPLES x COS_ZENITH_SAMPLES x BAND_COUNT
// R32F Texture2DArray: layer = spectral band, x = cosine-of-zenith axis, y = height axis --
// same linear (not Bruneton/Hillaire's nonlinear rho/d) grid the CPU table uses, since this
// bake has no realtime texel budget to protect either.
//
// Must match Spectral.SpectralRange.Default (380-780 nm, 32 bands).
#define BAND_COUNT 32

// Must match Spectral.AtmosphereMedium's constants exactly -- both the CPU reference model
// and this compute shader must agree on the physical medium.
#define BOTTOM_RADIUS_M 6360000.0
#define TOP_RADIUS_M 6420000.0
#define RAYLEIGH_SCALE_HEIGHT_M 8000.0
#define MIE_SCALE_HEIGHT_M 1200.0
#define OZONE_TENT_PEAK_HEIGHT_M 25000.0
#define OZONE_TENT_HALF_WIDTH_M 15000.0
#define PLANET_RADIUS_OFFSET_M 0.01
// AtmosphereMedium.MieScatteringCoefficientM1 / MieAbsorptionCoefficientM1: Mie is
// wavelength-flat, so these are plain scalars, not per-band arrays.
#define MIE_SCATTERING_COEFFICIENT_M1 3.996e-6
#define MIE_ABSORPTION_COEFFICIENT_M1 4.44e-7

// Must match Spectral.TransmittanceLut's private HeightSamples/CosZenithSamples/
// RayMarchSampleCount exactly -- Rendering.AtmosphereGpuBaker allocates the output texture
// to this same size.
#define HEIGHT_SAMPLES 64
#define COS_ZENITH_SAMPLES 64
#define RAY_MARCH_SAMPLE_COUNT 40

layout(local_size_x = 8, local_size_y = 8) in;

uniform float uRayleighCoefficient[BAND_COUNT]; // m^-1 at sea level, per band
uniform float uOzoneAbsorptionAtPeak[BAND_COUNT]; // m^-1 at ozone peak density, per band

layout(binding = 0, r32f) writeonly uniform image2DArray uTransmittanceOut;

// Ozone tent density profile (0..1) -- Spectral.AtmosphereMedium.Sample's densityOzone term.
float ozoneDensity(float heightM) {
    float d = heightM < OZONE_TENT_PEAK_HEIGHT_M
        ? heightM / OZONE_TENT_HALF_WIDTH_M - 2.0 / 3.0
        : -heightM / OZONE_TENT_HALF_WIDTH_M + 8.0 / 3.0;
    return clamp(d, 0.0, 1.0);
}

// Nearest non-negative intersection of a ray (origin, dir) with a sphere of `radius`
// centered at the world origin, or -1 if the ray misses or the sphere is entirely behind
// it. Ported from Spectral.AtmosphereMedium.RaySphereIntersectNearest.
float raySphereIntersectNearest(vec3 origin, vec3 dir, float radius) {
    float b = 2.0 * dot(dir, origin);
    float c = dot(origin, origin) - radius * radius;
    float discriminant = b * b - 4.0 * c;
    if (discriminant < 0.0)
        return -1.0;
    float sqrtDisc = sqrt(discriminant);
    float sol0 = (-b - sqrtDisc) * 0.5;
    float sol1 = (-b + sqrtDisc) * 0.5;
    if (sol0 < 0.0 && sol1 < 0.0)
        return -1.0;
    if (sol0 < 0.0)
        return max(0.0, sol1);
    if (sol1 < 0.0)
        return max(0.0, sol0);
    return max(0.0, min(sol0, sol1));
}

// Ground-sphere intersection with the same 1cm self-intersection nudge
// Spectral.AtmosphereRayMarch.RayGroundIntersectNearest applies.
float rayGroundIntersectNearest(vec3 origin, vec3 dir) {
    return raySphereIntersectNearest(
        origin + normalize(origin) * PLANET_RADIUS_OFFSET_M,
        dir,
        BOTTOM_RADIUS_M
    );
}

void main() {
    ivec2 texel = ivec2(gl_GlobalInvocationID.xy);
    if (texel.x >= COS_ZENITH_SAMPLES || texel.y >= HEIGHT_SAMPLES)
        return;

    float maxHeightM = TOP_RADIUS_M - BOTTOM_RADIUS_M;
    float heightM = maxHeightM * float(texel.y) / float(HEIGHT_SAMPLES - 1);
    float cosZenith = -1.0 + 2.0 * float(texel.x) / float(COS_ZENITH_SAMPLES - 1);

    vec3 origin = vec3(0.0, 0.0, heightM + BOTTOM_RADIUS_M);
    float sinZenith = sqrt(max(0.0, 1.0 - cosZenith * cosZenith));
    vec3 dir = vec3(sinZenith, 0.0, cosZenith);

    float tTop = raySphereIntersectNearest(origin, dir, TOP_RADIUS_M);
    float transmittance[BAND_COUNT];

    if (tTop < 0.0) {
        for (int band = 0; band < BAND_COUNT; ++band)
            transmittance[band] = 0.0;
    } else {
        // Clip at the ground, same as the CPU march -- a downward-pointing direction must
        // not march through the interior of the planet.
        float tBottom = rayGroundIntersectNearest(origin, dir);
        float tMax = tBottom >= 0.0 ? min(tBottom, tTop) : tTop;

        float opticalDepth[BAND_COUNT];
        for (int band = 0; band < BAND_COUNT; ++band)
            opticalDepth[band] = 0.0;

        float t = 0.0;
        for (int s = 0; s < RAY_MARCH_SAMPLE_COUNT; ++s) {
            float newT = tMax * (float(s) + 0.5) / float(RAY_MARCH_SAMPLE_COUNT);
            float dt = newT - t;
            t = newT;

            vec3 p = origin + dir * t;
            float height = length(p) - BOTTOM_RADIUS_M;
            float densityRayleigh = exp(-height / RAYLEIGH_SCALE_HEIGHT_M);
            float densityMie = exp(-height / MIE_SCALE_HEIGHT_M);
            float densityOzone = ozoneDensity(height);

            for (int band = 0; band < BAND_COUNT; ++band) {
                float extinction = uRayleighCoefficient[band] * densityRayleigh
                    + MIE_SCATTERING_COEFFICIENT_M1 * densityMie
                    + MIE_ABSORPTION_COEFFICIENT_M1 * densityMie
                    + uOzoneAbsorptionAtPeak[band] * densityOzone;
                opticalDepth[band] += extinction * dt;
            }
        }

        for (int band = 0; band < BAND_COUNT; ++band)
            transmittance[band] = exp(-opticalDepth[band]);
    }

    for (int band = 0; band < BAND_COUNT; ++band)
        imageStore(uTransmittanceOut, ivec3(texel, band), vec4(transmittance[band]));
}

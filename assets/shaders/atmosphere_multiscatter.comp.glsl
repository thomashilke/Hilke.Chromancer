#version 460 core

// GPU compute reimplementation of Spectral.MultipleScatteringLut.Build, driven by
// Rendering.AtmosphereGpuBaker -- see that type's doc comment. Fills a
// HEIGHT_SAMPLES x SUN_COS_ZENITH_SAMPLES x BAND_COUNT R32F Texture2DArray: for each grid
// cell, averages a 2nd-order single-scattering estimate over 64 deterministic stratified
// directions (S. Hillaire's EGSR 2020 8x8 Fibonacci-style sphere sampling), then
// extrapolates the full infinite series L2 + L2*f + L2*f^2 + ... = L2/(1-f) from that single
// 2nd-order sample. Must run after atmosphere_transmittance.comp.glsl's dispatch (with a
// GL_TEXTURE_FETCH_BARRIER_BIT in between -- see Rendering.GLShaderProgram.Dispatch) since
// this shader samples that shader's output as uTransmittanceLut.
//
// Must match Spectral.SpectralRange.Default (380-780 nm, 32 bands).
#define BAND_COUNT 32

#define PI 3.14159265358979323846

// Must match Spectral.AtmosphereMedium's constants exactly.
#define BOTTOM_RADIUS_M 6360000.0
#define TOP_RADIUS_M 6420000.0
#define RAYLEIGH_SCALE_HEIGHT_M 8000.0
#define MIE_SCALE_HEIGHT_M 1200.0
#define OZONE_TENT_PEAK_HEIGHT_M 25000.0
#define OZONE_TENT_HALF_WIDTH_M 15000.0
#define PLANET_RADIUS_OFFSET_M 0.01
#define MIE_SCATTERING_COEFFICIENT_M1 3.996e-6
#define MIE_ABSORPTION_COEFFICIENT_M1 4.44e-7

// Must match Spectral.MultipleScatteringLut's private HeightSamples/SunCosZenithSamples/
// DirectionGridSize/RayMarchSampleCount exactly.
#define HEIGHT_SAMPLES 32
#define SUN_COS_ZENITH_SAMPLES 32
#define DIRECTION_GRID_SIZE 8
#define DIRECTION_COUNT 64 // DIRECTION_GRID_SIZE * DIRECTION_GRID_SIZE
#define RAY_MARCH_SAMPLE_COUNT 20

// Must match atmosphere_transmittance.comp.glsl's output size -- the transmittance LUT this
// shader samples.
#define TRANSMITTANCE_HEIGHT_SAMPLES 64
#define TRANSMITTANCE_COS_ZENITH_SAMPLES 64

layout(local_size_x = 8, local_size_y = 8) in;

uniform float uRayleighCoefficient[BAND_COUNT];
uniform float uOzoneAbsorptionAtPeak[BAND_COUNT];
uniform float uGroundAlbedo[BAND_COUNT];
uniform sampler2DArray uTransmittanceLut;

layout(binding = 0, r32f) writeonly uniform image2DArray uMultiScatterOut;

float ozoneDensity(float heightM) {
    float d = heightM < OZONE_TENT_PEAK_HEIGHT_M
        ? heightM / OZONE_TENT_HALF_WIDTH_M - 2.0 / 3.0
        : -heightM / OZONE_TENT_HALF_WIDTH_M + 8.0 / 3.0;
    return clamp(d, 0.0, 1.0);
}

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

float rayGroundIntersectNearest(vec3 origin, vec3 dir) {
    return raySphereIntersectNearest(
        origin + normalize(origin) * PLANET_RADIUS_OFFSET_M,
        dir,
        BOTTOM_RADIUS_M
    );
}

// Bilinearly sampled transmittance-to-space, mirroring Spectral.TransmittanceLut.Sample:
// (index + 0.5) / N maps a clamped [0,1] grid fraction onto GL_LINEAR + CLAMP_TO_EDGE
// texture coordinates so hardware bilinear filtering reproduces the exact same
// endpoint-anchored linear interpolation the CPU table's Sample() does by hand.
float sampleTransmittanceLut(float heightM, float cosZenith, int band) {
    float maxHeightM = TOP_RADIUS_M - BOTTOM_RADIUS_M;
    float hf = clamp(heightM / maxHeightM, 0.0, 1.0);
    float cf = clamp((cosZenith + 1.0) * 0.5, 0.0, 1.0);
    float u = (cf * float(TRANSMITTANCE_COS_ZENITH_SAMPLES - 1) + 0.5)
        / float(TRANSMITTANCE_COS_ZENITH_SAMPLES);
    float v = (hf * float(TRANSMITTANCE_HEIGHT_SAMPLES - 1) + 0.5)
        / float(TRANSMITTANCE_HEIGHT_SAMPLES);
    return texture(uTransmittanceLut, vec3(u, v, float(band))).r;
}

// Single + isotropic-phase scattering estimate along one direction, ground-albedo bounce
// included, illuminant fixed at 1.0 -- mirrors Spectral.AtmosphereRayMarch.
// IntegrateScatteredLuminance called with multipleScatteringLut: null, useAnalyticPhase:
// false, ground: true, globalIlluminant: 1 ("ILLUMINANCE_IS_ONE"). Accumulates `l`
// (order-1 scattered radiance) and `multiScatAs1` (the "scattering as if inbound radiance
// were 1" accumulator the geometric-series extrapolation in main() uses).
void marchIsotropic(vec3 origin, vec3 dir, vec3 sunDir, out float l[BAND_COUNT], out float multiScatAs1[BAND_COUNT]) {
    for (int band = 0; band < BAND_COUNT; ++band) {
        l[band] = 0.0;
        multiScatAs1[band] = 0.0;
    }

    float tBottom = rayGroundIntersectNearest(origin, dir);
    float tTop = raySphereIntersectNearest(origin, dir, TOP_RADIUS_M);
    bool hasBottom = tBottom >= 0.0;
    bool hasTop = tTop >= 0.0;
    if (!hasBottom && !hasTop)
        return;
    float tMax = !hasBottom ? tTop : (hasTop ? min(tBottom, tTop) : tBottom);
    bool hitGround = hasBottom && tMax == tBottom;

    const float isotropicPhase = 1.0 / (4.0 * PI);

    float throughput[BAND_COUNT];
    for (int band = 0; band < BAND_COUNT; ++band)
        throughput[band] = 1.0;

    float t = 0.0;
    for (int s = 0; s < RAY_MARCH_SAMPLE_COUNT; ++s) {
        float newT = tMax * (float(s) + 0.3) / float(RAY_MARCH_SAMPLE_COUNT);
        float dt = newT - t;
        t = newT;

        vec3 p = origin + dir * t;
        float height = length(p) - BOTTOM_RADIUS_M;
        float densityRayleigh = exp(-height / RAYLEIGH_SCALE_HEIGHT_M);
        float densityMie = exp(-height / MIE_SCALE_HEIGHT_M);
        float densityOzone = ozoneDensity(height);
        float scatteringMie = MIE_SCATTERING_COEFFICIENT_M1 * densityMie;

        vec3 up = p / length(p);
        float sunZenithCosAngleAtP = dot(sunDir, up);
        float tEarth = raySphereIntersectNearest(p + up * PLANET_RADIUS_OFFSET_M, sunDir, BOTTOM_RADIUS_M);
        float earthShadow = tEarth >= 0.0 ? 0.0 : 1.0;

        for (int band = 0; band < BAND_COUNT; ++band) {
            float scatteringRayleigh = uRayleighCoefficient[band] * densityRayleigh;
            float scattering = scatteringRayleigh + scatteringMie;
            float extinction = scattering
                + MIE_ABSORPTION_COEFFICIENT_M1 * densityMie
                + uOzoneAbsorptionAtPeak[band] * densityOzone;

            float segmentTransmittance = exp(-extinction * dt);
            float transmittanceToSun = sampleTransmittanceLut(height, sunZenithCosAngleAtP, band);
            float phaseTimesScattering = scattering * isotropicPhase;
            float s0 = transmittanceToSun * phaseTimesScattering * earthShadow;

            float sInt = extinction == 0.0
                ? s0 * dt
                : (s0 - s0 * segmentTransmittance) / extinction;
            l[band] += throughput[band] * sInt;

            float msInt = extinction == 0.0
                ? scattering * dt
                : (scattering - scattering * segmentTransmittance) / extinction;
            multiScatAs1[band] += throughput[band] * msInt;

            throughput[band] *= segmentTransmittance;
        }
    }

    if (hitGround) {
        vec3 p = origin + dir * tBottom;
        vec3 up = p / length(p);
        float sunZenithCosAngleAtGround = dot(sunDir, up);
        float nDotL = clamp(dot(up, sunDir), 0.0, 1.0);
        for (int band = 0; band < BAND_COUNT; ++band) {
            float transmittanceToSun = sampleTransmittanceLut(0.0, sunZenithCosAngleAtGround, band);
            l[band] += transmittanceToSun * throughput[band] * uGroundAlbedo[band] * (nDotL / PI);
        }
    }
}

void main() {
    ivec2 texel = ivec2(gl_GlobalInvocationID.xy);
    if (texel.x >= SUN_COS_ZENITH_SAMPLES || texel.y >= HEIGHT_SAMPLES)
        return;

    float maxHeightM = TOP_RADIUS_M - BOTTOM_RADIUS_M;
    float heightM = maxHeightM * float(texel.y) / float(HEIGHT_SAMPLES - 1);
    float sunCosZenith = -1.0 + 2.0 * float(texel.x) / float(SUN_COS_ZENITH_SAMPLES - 1);
    float sinSunZenith = sqrt(max(0.0, 1.0 - sunCosZenith * sunCosZenith));
    vec3 sunDir = vec3(sinSunZenith, 0.0, sunCosZenith);
    vec3 origin = vec3(0.0, 0.0, heightM + BOTTOM_RADIUS_M);

    float sumL[BAND_COUNT];
    float sumMultiScatAs1[BAND_COUNT];
    for (int band = 0; band < BAND_COUNT; ++band) {
        sumL[band] = 0.0;
        sumMultiScatAs1[band] = 0.0;
    }

    for (int z = 0; z < DIRECTION_COUNT; ++z) {
        int gi = z / DIRECTION_GRID_SIZE;
        int gj = z % DIRECTION_GRID_SIZE;
        float randA = (0.5 + float(gi)) / float(DIRECTION_GRID_SIZE);
        float randB = (0.5 + float(gj)) / float(DIRECTION_GRID_SIZE);
        float theta = 2.0 * PI * randA;
        float phi = acos(1.0 - 2.0 * randB);
        float sinPhi = sin(phi);
        vec3 dir = vec3(cos(theta) * sinPhi, sin(theta) * sinPhi, cos(phi));

        float l[BAND_COUNT];
        float multiScatAs1[BAND_COUNT];
        marchIsotropic(origin, dir, sunDir, l, multiScatAs1);

        for (int band = 0; band < BAND_COUNT; ++band) {
            sumL[band] += l[band];
            sumMultiScatAs1[band] += multiScatAs1[band];
        }
    }

    // SphereSolidAngle/directionCount (per-direction quadrature weight) times IsotropicPhase
    // = 1/(4*pi) cancels to a plain mean over the DIRECTION_COUNT samples.
    for (int band = 0; band < BAND_COUNT; ++band) {
        float fMs = sumMultiScatAs1[band] / float(DIRECTION_COUNT);
        float l2 = sumL[band] / float(DIRECTION_COUNT);
        float value = l2 / max(1.0 - fMs, 0.001);
        imageStore(uMultiScatterOut, ivec3(texel, band), vec4(value));
    }
}

#version 460 core

// GPU compute reimplementation of Spectral.ClearSkyAtmosphere.SkyRadiance /
// Spectral.AtmosphereRayMarch.IntegrateScatteredLuminance, driven by
// Rendering.AtmosphereGpuBaker.BakeSkyRadiance -- writes per-band sky radiance (never the
// sun disk itself, matching the CPU model) into every texel of the bound output image, an
// equirectangular width x height x BAND_COUNT R32F Texture2DArray (see
// Rendering.AtmosphereSkyTexture.UvToDirection for the horizon-biased direction<->UV
// convention ported below). Must run after atmosphere_transmittance.comp.glsl
// and atmosphere_multiscatter.comp.glsl's dispatches (with a GL_TEXTURE_FETCH_BARRIER_BIT in
// between -- see Rendering.GLShaderProgram.Dispatch) since this shader samples both of their
// outputs as uTransmittanceLut/uMultiScatterLut.
//
// Must match Spectral.SpectralRange.Default (380-780 nm, 32 bands).
#define BAND_COUNT 32

#define PI 3.14159265358979323846

// Must match Spectral.AtmosphereMedium's constants exactly.
#define BOTTOM_RADIUS_M 6360000.0
#define TOP_RADIUS_M 6420000.0
#define RAYLEIGH_SCALE_HEIGHT_M 8000.0
#define MIE_SCALE_HEIGHT_M 1200.0
#define MIE_PHASE_G 0.8
#define OZONE_TENT_PEAK_HEIGHT_M 25000.0
#define OZONE_TENT_HALF_WIDTH_M 15000.0
#define PLANET_RADIUS_OFFSET_M 0.01
#define MIE_SCATTERING_COEFFICIENT_M1 3.996e-6
#define MIE_ABSORPTION_COEFFICIENT_M1 4.44e-7

// Must match Spectral.ClearSkyAtmosphere's private SkyRadianceSampleCount exactly.
#define SKY_RADIANCE_SAMPLE_COUNT 64

// Must match atmosphere_transmittance.comp.glsl / atmosphere_multiscatter.comp.glsl's
// respective output sizes -- the two LUTs this shader samples.
#define TRANSMITTANCE_HEIGHT_SAMPLES 64
#define TRANSMITTANCE_COS_ZENITH_SAMPLES 64
#define MULTISCATTER_HEIGHT_SAMPLES 32
#define MULTISCATTER_SUN_COS_ZENITH_SAMPLES 32

layout(local_size_x = 8, local_size_y = 8) in;

uniform float uRayleighCoefficient[BAND_COUNT];
uniform float uOzoneAbsorptionAtPeak[BAND_COUNT];
uniform float uGroundAlbedo[BAND_COUNT];
uniform float uSolarIrradiance[BAND_COUNT]; // W.m^-2.nm^-1, per band -- the ray march's illuminant
uniform sampler2DArray uTransmittanceLut;
uniform sampler2DArray uMultiScatterLut;
uniform vec3 uSunDirectionWorld;
uniform float uObserverHeightM;

layout(binding = 0, r32f) writeonly uniform image2DArray uSkyRadianceOut;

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

// Mirrors Spectral.MultipleScatteringLut.Sample's same endpoint-anchored bilinear remap.
float sampleMultiScatterLut(float heightM, float sunCosZenith, int band) {
    float maxHeightM = TOP_RADIUS_M - BOTTOM_RADIUS_M;
    float hf = clamp(heightM / maxHeightM, 0.0, 1.0);
    float sf = clamp((sunCosZenith + 1.0) * 0.5, 0.0, 1.0);
    float u = (sf * float(MULTISCATTER_SUN_COS_ZENITH_SAMPLES - 1) + 0.5)
        / float(MULTISCATTER_SUN_COS_ZENITH_SAMPLES);
    float v = (hf * float(MULTISCATTER_HEIGHT_SAMPLES - 1) + 0.5)
        / float(MULTISCATTER_HEIGHT_SAMPLES);
    return texture(uMultiScatterLut, vec3(u, v, float(band))).r;
}

// Spectral.AtmosphereMedium.RayleighPhase / CornetteShanksMiePhase.
float rayleighPhase(float mu) {
    return 3.0 / (16.0 * PI) * (1.0 + mu * mu);
}

float miePhase(float g, float mu) {
    float k = 3.0 * (1.0 - g * g) / (8.0 * PI * (2.0 + g * g));
    return k * (1.0 + mu * mu) / pow(1.0 + g * g + 2.0 * g * mu, 1.5);
}

// Mirrors Spectral.AtmosphereRayMarch.IntegrateScatteredLuminance called with
// multipleScatteringLut: the finished table, useAnalyticPhase: true, ground: true,
// sampleCount: SKY_RADIANCE_SAMPLE_COUNT, globalIlluminant: uSolarIrradiance -- the full
// single + multiple scattering + planet self-shadowing + Lambertian ground bounce march.
void marchSkyRadiance(vec3 origin, vec3 dir, vec3 sunDir, out float lOut[BAND_COUNT]) {
    for (int band = 0; band < BAND_COUNT; ++band)
        lOut[band] = 0.0;

    float tBottom = rayGroundIntersectNearest(origin, dir);
    float tTop = raySphereIntersectNearest(origin, dir, TOP_RADIUS_M);
    bool hasBottom = tBottom >= 0.0;
    bool hasTop = tTop >= 0.0;
    if (!hasBottom && !hasTop)
        return;
    float tMax = !hasBottom ? tTop : (hasTop ? min(tBottom, tTop) : tBottom);
    bool hitGround = hasBottom && tMax == tBottom;

    float mu = dot(sunDir, dir);
    float rayleighPhaseValue = rayleighPhase(mu);
    float miePhaseValue = miePhase(MIE_PHASE_G, -mu);

    float throughput[BAND_COUNT];
    for (int band = 0; band < BAND_COUNT; ++band)
        throughput[band] = 1.0;

    float t = 0.0;
    for (int s = 0; s < SKY_RADIANCE_SAMPLE_COUNT; ++s) {
        float newT = tMax * (float(s) + 0.3) / float(SKY_RADIANCE_SAMPLE_COUNT);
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
            float multiScatteredLuminance = sampleMultiScatterLut(height, sunZenithCosAngleAtP, band);
            float phaseTimesScattering = scatteringMie * miePhaseValue + scatteringRayleigh * rayleighPhaseValue;

            float s0 = uSolarIrradiance[band] * (
                transmittanceToSun * phaseTimesScattering * earthShadow
                + multiScatteredLuminance * scattering
            );
            float sInt = extinction == 0.0
                ? s0 * dt
                : (s0 - s0 * segmentTransmittance) / extinction;
            lOut[band] += throughput[band] * sInt;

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
            lOut[band] += uSolarIrradiance[band] * transmittanceToSun * throughput[band]
                * uGroundAlbedo[band] * (nDotL / PI);
        }
    }
}

void main() {
    ivec3 outSize = imageSize(uSkyRadianceOut);
    ivec2 texel = ivec2(gl_GlobalInvocationID.xy);
    if (texel.x >= outSize.x || texel.y >= outSize.y)
        return;

    // Rendering.AtmosphereSkyTexture.UvToDirection, ported: u is the standard
    // atan2-based longitude; v applies a horizon-biased latitude warp (see that method's
    // doc comment for why -- a uniform latitude spacing would put only ~2.8 degrees between
    // samples straddling the horizon, where ClearSkyAtmosphere.SkyRadiance's ray march has a
    // near-discontinuity between hitting the ground and grazing into open sky). u=0.5,v=0.5
    // faces (0,0,-1); v=0 is the +Y pole.
    float u = (float(texel.x) + 0.5) / float(outSize.x);
    float v = (float(texel.y) + 0.5) / float(outSize.y);
    float phi = (u - 0.5) * 2.0 * PI;
    float a = 2.0 * v - 1.0;
    float t = sign(a) * a * a;
    float elevation = -t * (PI * 0.5); // +pi/2 zenith, -pi/2 nadir, 0 at the horizon
    float sinTheta = cos(elevation); // theta = pi/2 - elevation
    vec3 direction = vec3(sinTheta * sin(phi), sin(elevation), -sinTheta * cos(phi));

    // Rendering.AtmosphereSkyTexture.ComputeViewParameters, ported.
    vec3 sunDirWorld = normalize(uSunDirectionWorld);
    vec3 up = vec3(0.0, 1.0, 0.0);
    float viewCosZenith = dot(direction, up);
    vec3 dirHoriz = direction - up * viewCosZenith;
    vec3 sunHoriz = sunDirWorld - up * dot(sunDirWorld, up);
    float dirLen = length(dirHoriz);
    float sunLen = length(sunHoriz);
    float sunRelativeAzimuthCos = 1.0;
    if (dirLen >= 1e-6 && sunLen >= 1e-6)
        sunRelativeAzimuthCos = clamp(dot(dirHoriz / dirLen, sunHoriz / sunLen), -1.0, 1.0);
    float sunCosZenith = dot(sunDirWorld, up);

    // Spectral.ClearSkyAtmosphere.SkyRadiance's local ray-march frame.
    vec3 origin = vec3(0.0, 0.0, uObserverHeightM + BOTTOM_RADIUS_M);
    float sinViewZenith = sqrt(max(0.0, 1.0 - viewCosZenith * viewCosZenith));
    float sinAzimuth = sqrt(max(0.0, 1.0 - sunRelativeAzimuthCos * sunRelativeAzimuthCos));
    vec3 dir = vec3(sinViewZenith * sunRelativeAzimuthCos, sinViewZenith * sinAzimuth, viewCosZenith);
    float sinSunZenith = sqrt(max(0.0, 1.0 - sunCosZenith * sunCosZenith));
    vec3 sunDir = vec3(sinSunZenith, 0.0, sunCosZenith);

    float l[BAND_COUNT];
    marchSkyRadiance(origin, dir, sunDir, l);

    for (int band = 0; band < BAND_COUNT; ++band)
        imageStore(uSkyRadianceOut, ivec3(texel, band), vec4(l[band]));
}

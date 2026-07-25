#pragma vertex
#version 460 core

layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aTexCoord;
layout(location = 3) in vec4 aTangent;

uniform mat4 uModel;
uniform mat4 uMvp;

out vec3 vWorldNormal;
out vec3 vWorldPos;

void main() {
    vWorldNormal = mat3(uModel) * aNormal;
    vWorldPos = (uModel * vec4(aPosition, 1.0)).xyz;
    gl_Position = uMvp * vec4(aPosition, 1.0);
}

#pragma fragment
#version 460 core

// Must match Spectral.SpectralRange.Default (380-780 nm, 32 bands) -- Rendering's
// SpectralShadingPass uploads exactly this many CMF/illuminant samples per array below.
#define BAND_COUNT 32

// Must match Rendering.SpectralShadingPass.MaxLights -- extra Scene.Lights beyond this
// bound are silently dropped by the pass, same "fixed N, not general" style as BAND_COUNT.
#define MAX_LIGHTS 4

in vec3 vWorldNormal;
in vec3 vWorldPos;

out vec4 FragXyz;

// Globals every material family's fragment shader must accept -- uploaded once per draw
// call by SpectralShadingPass itself, not by the material (see Rendering.IMaterialFamily's
// "shading pipeline contract" doc comment).
uniform int uLightCount;
uniform vec3 uLightDirectionWorld[MAX_LIGHTS]; // point *toward* each light, normalized
uniform float uIlluminant[MAX_LIGHTS][BAND_COUNT]; // relative spectral power distribution, per light
uniform float uXBar[BAND_COUNT];
uniform float uYBar[BAND_COUNT];
uniform float uZBar[BAND_COUNT];
uniform float uBandWidthNm;
uniform vec3 uCameraPositionWorld;

// This material family's own parameters -- uploaded by Rendering.MetallicRoughnessMaterial's
// BindParameters, not the pass.
uniform float uBaseColor[BAND_COUNT]; // per-band diffuse albedo (dielectric) / specular F0 (metal), [0, 1]
uniform float uMetallic; // 0 = dielectric, 1 = metal
uniform float uRoughness; // perceptual roughness, [0, 1]; alpha = roughness^2
uniform bool uMultiScatterCompensation; // Kulla & Conty 2017 energy-compensation toggle, off by default
uniform bool uBeckmannDistribution; // false = GGX (default), true = Beckmann -- mirror-facet path only
uniform bool uLambertianFacets; // false = Cook-Torrance/specular facets (default), true = Oren-Nayar/Lambertian facets

// Must match Materials.MicrofacetDistribution.GgxEssTableSamples -- the GGX multi-scatter
// energy-compensation table (see ggxEss/ggxEavg below), uploaded once per draw call by
// BindParameters alongside uBaseColor even though (unlike uBaseColor) it never varies
// across entities -- it depends only on the universal GGX model, not this instance's
// parameters. Uploaded (and cheap) even when uMultiScatterCompensation is false.
#define GGX_ESS_TABLE_SAMPLES 17
uniform float uGgxEssTable[GGX_ESS_TABLE_SAMPLES * GGX_ESS_TABLE_SAMPLES];
uniform float uGgxEavgTable[GGX_ESS_TABLE_SAMPLES];

// Image-based ambient lighting -- see lambertian.glsl's matching block for the shared
// sigmoidPolynomial/directionToEquirectangularUv helpers (duplicated per-shader, same as
// ggxD/ggxG1 already are). Both env textures hold baked-in radiance directly (unlike
// uBaseColor, which is multiplied by the *real* uIlluminant above) -- reconstructing them
// needs uEnvironmentIlluminant (see lambertian.glsl's matching uniform doc comment and
// Spectral.RgbSpectralUpsampling.ReferenceIlluminantPerBand) or the reconstructed hue
// drifts from the original color (worst for saturated colors, e.g. a clear sky's blue
// reading green).
uniform sampler2D uEnvironmentIrradiance; // diffuse term, sampled by the surface normal
uniform sampler2D uEnvironmentRadiance;   // specular term, sampled by the mirror-reflection
                                           // vector at a roughness-selected mip level (see
                                           // Rendering.EnvironmentMapAssetImporter's
                                           // GGX-prefiltered mip chain). Both are RGBA:
                                           // RGB holds Jakob-Hanika (C0,C1,C2), alpha holds
                                           // a linear scale (1.0 for ordinary LDR-sourced
                                           // environments; see Rendering.EnvironmentTextures'
                                           // doc comment for the genuinely-HDR case).
uniform bool uHasEnvironment;
uniform float uEnvironmentIntensity;
uniform float uEnvironmentMaxLod; // Rendering.EnvironmentLight.MaxLod
uniform float uEnvironmentIlluminant[BAND_COUNT];

const float PI = 3.14159265358979323846;
const float DIELECTRIC_F0 = 0.04;
const float MIN_ALPHA = 1e-4;
const float MIN_COS_THETA_O = 1e-2;
const float MIN_ONE_MINUS_EAVG = 1e-4;

// GGX (Trowbridge-Reitz) normal distribution function -- mirrors
// Materials.MicrofacetDistribution.D's MicrofacetDistributionType.Ggx branch.
float ggxD(float cosThetaM, float alpha) {
    if (cosThetaM <= 0.0) return 0.0;
    float alpha2 = alpha * alpha;
    float cos2 = cosThetaM * cosThetaM;
    float denom = cos2 * (alpha2 - 1.0) + 1.0;
    return alpha2 / (PI * denom * denom);
}

// Smith monodirectional GGX masking/shadowing G1 -- mirrors
// Materials.MicrofacetDistribution.G1's MicrofacetDistributionType.Ggx branch.
float ggxG1(float cosThetaV, float alpha) {
    if (cosThetaV <= 0.0) return 0.0;
    float tan2ThetaV = (1.0 - cosThetaV * cosThetaV) / (cosThetaV * cosThetaV);
    if (tan2ThetaV <= 0.0) return 1.0;
    return 2.0 / (1.0 + sqrt(1.0 + alpha * alpha * tan2ThetaV));
}

// Beckmann normal distribution function -- mirrors Materials.MicrofacetDistribution.D's
// MicrofacetDistributionType.Beckmann branch.
float beckmannD(float cosThetaM, float alpha) {
    if (cosThetaM <= 0.0) return 0.0;
    float alpha2 = alpha * alpha;
    float cos2 = cosThetaM * cosThetaM;
    float tan2ThetaM = (1.0 - cos2) / cos2;
    return exp(-tan2ThetaM / alpha2) / (PI * alpha2 * cos2 * cos2);
}

// Smith monodirectional Beckmann masking/shadowing G1 (Walter et al. 2007 eq. 27
// rational approximation) -- mirrors Materials.MicrofacetDistribution.BeckmannG1 exactly.
float beckmannG1(float cosThetaV, float alpha) {
    if (cosThetaV <= 0.0) return 0.0;
    float tan2ThetaV = (1.0 - cosThetaV * cosThetaV) / (cosThetaV * cosThetaV);
    if (tan2ThetaV <= 0.0) return 1.0;
    float a = 1.0 / (alpha * sqrt(tan2ThetaV));
    if (a >= 1.6) return 1.0;
    float a2 = a * a;
    return (3.535 * a + 2.181 * a2) / (1.0 + 2.276 * a + 2.577 * a2);
}

// Oren-Nayar (1994) qualitative rough-diffuse geometric factor -- mirrors
// Materials.OrenNayarDistribution.GeometricFactor exactly (sigma = roughness * PI/2).
float orenNayarGeometricFactor(vec3 wi, vec3 wo, vec3 n, float cosThetaI, float cosThetaO, float roughness) {
    float sigma = roughness * (PI * 0.5);
    float sigma2 = sigma * sigma;
    float a = 1.0 - 0.5 * sigma2 / (sigma2 + 0.33);
    float b = 0.45 * sigma2 / (sigma2 + 0.09);

    float sinThetaI = sqrt(max(0.0, 1.0 - cosThetaI * cosThetaI));
    float sinThetaO = sqrt(max(0.0, 1.0 - cosThetaO * cosThetaO));

    float sinAlpha, tanBeta;
    if (cosThetaI >= cosThetaO) {
        sinAlpha = sinThetaO;
        tanBeta = sinThetaI / cosThetaI;
    } else {
        sinAlpha = sinThetaI;
        tanBeta = sinThetaO / cosThetaO;
    }

    vec3 wiPerp = wi - n * cosThetaI;
    vec3 woPerp = wo - n * cosThetaO;
    float lenWiPerp = length(wiPerp);
    float lenWoPerp = length(woPerp);
    float cosPhiDiff = (lenWiPerp > 1e-6 && lenWoPerp > 1e-6)
        ? dot(wiPerp, woPerp) / (lenWiPerp * lenWoPerp)
        : 0.0;

    return a + b * max(0.0, cosPhiDiff) * sinAlpha * tanBeta;
}

// Bilinear lookup into uGgxEssTable -- mirrors Materials.MicrofacetDistribution.Ess (same
// table, uploaded once by Rendering.MetallicRoughnessMaterial.BindParameters).
float ggxEss(float cosThetaV, float alpha) {
    float roughness = clamp(sqrt(alpha), 0.0, 1.0);
    float mu = clamp(cosThetaV, 0.0, 1.0);
    float r = roughness * float(GGX_ESS_TABLE_SAMPLES - 1);
    float m = mu * float(GGX_ESS_TABLE_SAMPLES - 1);
    int r0 = clamp(int(floor(r)), 0, GGX_ESS_TABLE_SAMPLES - 2);
    int m0 = clamp(int(floor(m)), 0, GGX_ESS_TABLE_SAMPLES - 2);
    float tr = clamp(r - float(r0), 0.0, 1.0);
    float tm = clamp(m - float(m0), 0.0, 1.0);

    float v00 = uGgxEssTable[r0 * GGX_ESS_TABLE_SAMPLES + m0];
    float v01 = uGgxEssTable[r0 * GGX_ESS_TABLE_SAMPLES + m0 + 1];
    float v10 = uGgxEssTable[(r0 + 1) * GGX_ESS_TABLE_SAMPLES + m0];
    float v11 = uGgxEssTable[(r0 + 1) * GGX_ESS_TABLE_SAMPLES + m0 + 1];

    float v0 = mix(v00, v01, tm);
    float v1 = mix(v10, v11, tm);
    return mix(v0, v1, tr);
}

// Linear lookup into uGgxEavgTable -- mirrors Materials.MicrofacetDistribution.Eavg.
float ggxEavg(float alpha) {
    float roughness = clamp(sqrt(alpha), 0.0, 1.0);
    float r = roughness * float(GGX_ESS_TABLE_SAMPLES - 1);
    int r0 = clamp(int(floor(r)), 0, GGX_ESS_TABLE_SAMPLES - 2);
    float t = clamp(r - float(r0), 0.0, 1.0);
    return mix(uGgxEavgTable[r0], uGgxEavgTable[r0 + 1], t);
}

float sigmoidPolynomial(vec3 c, float x) {
    float v = (c.z * x + c.y) * x + c.x;
    return 0.5 + v / (2.0 * sqrt(1.0 + v * v));
}

vec2 directionToEquirectangularUv(vec3 d) {
    float u = atan(d.x, -d.z) / (2.0 * PI) + 0.5;
    float v = acos(clamp(d.y, -1.0, 1.0)) / PI;
    return vec2(u, v);
}

// Same per-band formula as Rendering.SpectralMetallicRoughnessShading.Shade: for
// uLambertianFacets == false (Cook-Torrance/specular, default), outgoing
// radiance(lambda) = illuminant(lambda) * (diffuse(lambda) + specular(lambda)) * cosThetaI,
// diffuse = (1 - F) * (1 - metallic) * baseColor / pi, specular = F * D * G / (4 cosI cosO),
// F = Schlick(mix(0.04, baseColor, metallic), cosThetaIH); for uLambertianFacets == true
// (Oren-Nayar), radiance(lambda) = illuminant(lambda) * baseColor(lambda) *
// orenNayarGeometricFactor / pi * cosThetaI -- no Fresnel/metallic/specular terms at all.
// Both rectangular-quadrature integrated against the CIE 1931 color-matching functions ->
// XYZ, summed over every light then every band, same pattern as lambertian.glsl one level up.
void main() {
    vec3 n = normalize(vWorldNormal);
    vec3 wo = normalize(uCameraPositionWorld - vWorldPos);
    // Floor rather than hard-gate on cosThetaO > 0: a faceted mesh's per-vertex normals,
    // linearly interpolated across each triangle, drift from the true (analytic) surface
    // normal the most right at the view-grazing silhouette -- enough for an individual
    // pixel's interpolated normal to dip *below* the geometric horizon (cosThetaO <= 0)
    // even though the true curved surface there is still just barely visible. Branching
    // on that sign flip (this shader's previous behavior) discarded the whole specular +
    // IBL contribution for those pixels, speckling the silhouette with black dots that
    // track the mesh's triangulation rather than the sphere's actual edge. Clamping
    // keeps every term finite and continuous through that geometric noise instead
    // -- for metals this also means the true grazing-incidence Fresnel brightening (F -> 1
    // as cosThetaO -> 0) shows through as a bright rim rather than being thrown away.
    float cosThetaO = max(dot(n, wo), MIN_COS_THETA_O);

    float alpha = max(uRoughness * uRoughness, MIN_ALPHA);

    float x = 0.0;
    float y = 0.0;
    float z = 0.0;

    int lightCount = min(uLightCount, MAX_LIGHTS);
    for (int lightIndex = 0; lightIndex < lightCount; ++lightIndex) {
        vec3 wi = uLightDirectionWorld[lightIndex];
        float cosThetaI = dot(n, wi);
        if (cosThetaI <= 0.0) continue;

        if (uLambertianFacets) {
            // Oren-Nayar rough-diffuse facets: no specular lobe, no metalness, no
            // multi-scatter compensation -- mirrors
            // Rendering.SpectralMetallicRoughnessShading.Shade's Lambertian-facets branch.
            float orenNayarFactor = orenNayarGeometricFactor(wi, wo, n, cosThetaI, cosThetaO, uRoughness);
            for (int band = 0; band < BAND_COUNT; ++band) {
                float diffuse = uBaseColor[band] * orenNayarFactor / PI;
                float radiance = uIlluminant[lightIndex][band] * diffuse * cosThetaI;
                x += radiance * uXBar[band];
                y += radiance * uYBar[band];
                z += radiance * uZBar[band];
            }
            continue;
        }

        vec3 wm = normalize(wi + wo);
        float cosThetaM = clamp(dot(wm, n), -1.0, 1.0);
        float cosThetaIH = clamp(dot(wi, wm), 0.0, 1.0);

        float d, g;
        if (uBeckmannDistribution) {
            d = beckmannD(cosThetaM, alpha);
            g = beckmannG1(cosThetaI, alpha) * beckmannG1(cosThetaO, alpha);
        } else {
            d = ggxD(cosThetaM, alpha);
            g = ggxG1(cosThetaI, alpha) * ggxG1(cosThetaO, alpha);
        }
        float schlick = pow(1.0 - cosThetaIH, 5.0);

        // Kulla & Conty 2017 multi-scatter energy compensation, off by default (see
        // Rendering.MetallicRoughnessMaterial.Parameters.MultiScatterCompensation's doc
        // comment for when it is and is not a good fit): how much energy the
        // single-scatter specular term below loses to unmodeled inter-reflection between
        // microfacets, recovered as an extra uniformly-distributed lobe when enabled --
        // mirrors Rendering.SpectralMetallicRoughnessShading.Shade's matching term exactly
        // (not applied to the image-based-lighting branch below, which uses a different
        // prefiltered-environment approximation this compensation wasn't derived for).
        float multiScatterShape = 0.0;
        float eavg = 0.0;
        if (uMultiScatterCompensation) {
            float essI = ggxEss(cosThetaI, alpha);
            float essO = ggxEss(cosThetaO, alpha);
            eavg = ggxEavg(alpha);
            multiScatterShape = (1.0 - essI) * (1.0 - essO)
                / (PI * max(MIN_ONE_MINUS_EAVG, 1.0 - eavg));
        }

        for (int band = 0; band < BAND_COUNT; ++band) {
            float baseColor = uBaseColor[band];
            float f0 = mix(DIELECTRIC_F0, baseColor, uMetallic);
            float fresnel = f0 + (1.0 - f0) * schlick;
            float fms = 0.0;
            if (uMultiScatterCompensation) {
                float favg = f0 + (1.0 - f0) / 21.0; // hemispherical average of Schlick Fresnel
                fms = favg * favg * eavg / max(MIN_ONE_MINUS_EAVG, 1.0 - favg * (1.0 - eavg));
            }

            float diffuse = (1.0 - fresnel) * (1.0 - uMetallic) * baseColor / PI;
            float specular = fresnel * d * g / (4.0 * cosThetaI * cosThetaO)
                + fms * multiScatterShape;

            float radiance = uIlluminant[lightIndex][band] * (diffuse + specular) * cosThetaI;
            x += radiance * uXBar[band];
            y += radiance * uYBar[band];
            z += radiance * uZBar[band];
        }
    }

    if (uHasEnvironment) {
        vec4 diffCoeffs = texture(uEnvironmentIrradiance, directionToEquirectangularUv(n));

        if (uLambertianFacets) {
            for (int band = 0; band < BAND_COUNT; ++band) {
                float bandX = 2.0 * (float(band) + 0.5) / float(BAND_COUNT) - 1.0;
                float diffIrradiance = sigmoidPolynomial(diffCoeffs.rgb, bandX) * diffCoeffs.a * uEnvironmentIlluminant[band] * uEnvironmentIntensity;
                float radiance = diffIrradiance * uBaseColor[band] / PI;
                x += radiance * uXBar[band];
                y += radiance * uYBar[band];
                z += radiance * uZBar[band];
            }
        } else {
            vec3 r = reflect(-wo, n);
            vec4 specCoeffs = textureLod(
                uEnvironmentRadiance,
                directionToEquirectangularUv(r),
                uRoughness * uEnvironmentMaxLod
            );
            float schlickEnv = pow(1.0 - cosThetaO, 5.0);

            for (int band = 0; band < BAND_COUNT; ++band) {
                float bandX = 2.0 * (float(band) + 0.5) / float(BAND_COUNT) - 1.0;
                float baseColor = uBaseColor[band];
                float f0 = mix(DIELECTRIC_F0, baseColor, uMetallic);
                float fresnelEnv = f0 + (1.0 - f0) * schlickEnv;

                float specRadiance = sigmoidPolynomial(specCoeffs.rgb, bandX) * specCoeffs.a * uEnvironmentIlluminant[band] * uEnvironmentIntensity * fresnelEnv;
                float diffIrradiance = sigmoidPolynomial(diffCoeffs.rgb, bandX) * diffCoeffs.a * uEnvironmentIlluminant[band] * uEnvironmentIntensity;
                float diffRadiance = diffIrradiance * (1.0 - fresnelEnv) * (1.0 - uMetallic) * baseColor / PI;

                float radiance = specRadiance + diffRadiance;
                x += radiance * uXBar[band];
                y += radiance * uYBar[band];
                z += radiance * uZBar[band];
            }
        }
    }

    FragXyz = vec4(x * uBandWidthNm, y * uBandWidthNm, z * uBandWidthNm, 1.0);
}

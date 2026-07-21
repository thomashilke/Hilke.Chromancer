#pragma vertex
#version 460 core

layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aTexCoord;
layout(location = 3) in vec4 aTangent;

uniform mat4 uModel;
uniform mat4 uMvp;

out vec3 vWorldNormal;

void main() {
    vWorldNormal = mat3(uModel) * aNormal;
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

out vec4 FragXyz;

// Globals every material family's fragment shader must accept -- uploaded once per draw
// call by SpectralShadingPass itself, not by the material (see Rendering.IMaterial's
// "shading pipeline contract" doc comment).
uniform int uLightCount;
uniform vec3 uLightDirectionWorld[MAX_LIGHTS]; // point *toward* each light, normalized
uniform float uIlluminant[MAX_LIGHTS][BAND_COUNT]; // relative spectral power distribution, per light
uniform float uXBar[BAND_COUNT];
uniform float uYBar[BAND_COUNT];
uniform float uZBar[BAND_COUNT];
uniform float uBandWidthNm;

// This material family's own parameter -- uploaded by Rendering.LambertianMaterial's
// BindUniforms, not the pass.
uniform float uReflectance[BAND_COUNT]; // unitless Lambertian albedo per band, [0, 1]

// Same per-band Lambertian formula as Rendering.SpectralLambertianShading.Shade:
// outgoing radiance(lambda) = illuminant(lambda) * reflectance(lambda) / pi * cosTheta,
// rectangular-quadrature integrated against the CIE 1931 color-matching functions -> XYZ,
// summed over every light (outer loop) then every band (inner loop) -- same pattern, one
// level up.
void main() {
    vec3 n = normalize(vWorldNormal);

    float x = 0.0;
    float y = 0.0;
    float z = 0.0;
    int lightCount = min(uLightCount, MAX_LIGHTS);
    for (int lightIndex = 0; lightIndex < lightCount; ++lightIndex) {
        float cosTheta = max(dot(n, uLightDirectionWorld[lightIndex]), 0.0);
        float lambertianFactor = cosTheta / 3.14159265358979323846;

        for (int band = 0; band < BAND_COUNT; ++band) {
            float radiance = uIlluminant[lightIndex][band] * uReflectance[band] * lambertianFactor;
            x += radiance * uXBar[band];
            y += radiance * uYBar[band];
            z += radiance * uZBar[band];
        }
    }

    FragXyz = vec4(x * uBandWidthNm, y * uBandWidthNm, z * uBandWidthNm, 1.0);
}

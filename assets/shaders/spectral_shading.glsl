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
// SpectralShadingPass uploads exactly this many samples per array below.
#define BAND_COUNT 32

in vec3 vWorldNormal;

out vec4 FragXyz;

uniform vec3 uLightDirectionWorld; // points *toward* the light, normalized
uniform float uIlluminant[BAND_COUNT]; // relative spectral power distribution
uniform float uReflectance[BAND_COUNT]; // unitless Lambertian albedo per band, [0, 1]
uniform float uXBar[BAND_COUNT];
uniform float uYBar[BAND_COUNT];
uniform float uZBar[BAND_COUNT];
uniform float uBandWidthNm;

// Same per-band Lambertian formula as Rendering.SpectralLambertianShading.Shade:
// outgoing radiance(lambda) = illuminant(lambda) * reflectance(lambda) / pi * cosTheta,
// rectangular-quadrature integrated against the CIE 1931 color-matching functions -> XYZ.
void main() {
    vec3 n = normalize(vWorldNormal);
    float cosTheta = max(dot(n, uLightDirectionWorld), 0.0);
    float lambertianFactor = cosTheta / 3.14159265358979323846;

    float x = 0.0;
    float y = 0.0;
    float z = 0.0;
    for (int i = 0; i < BAND_COUNT; ++i) {
        float radiance = uIlluminant[i] * uReflectance[i] * lambertianFactor;
        x += radiance * uXBar[i];
        y += radiance * uYBar[i];
        z += radiance * uZBar[i];
    }

    FragXyz = vec4(x * uBandWidthNm, y * uBandWidthNm, z * uBandWidthNm, 1.0);
}

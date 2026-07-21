#pragma vertex
#version 460 core

layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aTexCoord;
layout(location = 3) in vec4 aTangent;

uniform mat4 uModel;
uniform mat4 uMvp;

out vec3 vWorldPos;

void main() {
    vWorldPos = (uModel * vec4(aPosition, 1.0)).xyz;
    gl_Position = uMvp * vec4(aPosition, 1.0);
}

#pragma fragment
#version 460 core

// Must match Spectral.SpectralRange.Default (380-780 nm, 32 bands) -- Rendering's
// SpectralShadingPass uploads exactly this many CMF samples per array below.
#define BAND_COUNT 32

in vec3 vWorldPos;

out vec4 FragXyz;

// Globals every material family's fragment shader must accept -- uploaded once per draw
// call by SpectralShadingPass itself, not by the material (see Rendering.IMaterialFamily's
// "shading pipeline contract" doc comment). SkyMaterial only needs the subset below --
// uLightCount/uLightDirectionWorld/uIlluminant are left undeclared; SpectralShadingPass
// still uploads them, but GLShaderProgram.SetUniform silently no-ops for a uniform name a
// shader doesn't declare.
uniform float uXBar[BAND_COUNT];
uniform float uYBar[BAND_COUNT];
uniform float uZBar[BAND_COUNT];
uniform float uBandWidthNm;
uniform vec3 uCameraPositionWorld;

// Rendering.EnvironmentLight's specular radiance texture, sampled here at an explicit
// LOD 0 -- the exact unfiltered source image (Assets.SpectralImageSource.Upsample), not
// the GGX-prefiltered blur levels 1..N-1 that MetallicRoughnessMaterial's glossy
// reflections sample (see Rendering.EnvironmentMapAssetImporter). Automatic mip selection
// would pick one of those blur levels near the poles (high screen-space UV derivative),
// incorrectly softening the sky itself.
uniform sampler2D uEnvironmentRadiance;
uniform bool uHasEnvironment;
uniform float uEnvironmentIntensity;

// Mirrors Spectral.SigmoidPolynomial.Sigmoid/Evaluate exactly -- see lambertian.glsl's
// matching block for the shared IBL helpers (duplicated per-shader, same as ggxD/ggxG1).
float sigmoidPolynomial(vec3 c, float x) {
    float v = (c.z * x + c.y) * x + c.x;
    return 0.5 + v / (2.0 * sqrt(1.0 + v * v));
}

vec2 directionToEquirectangularUv(vec3 d) {
    float u = atan(d.x, -d.z) / (2.0 * 3.14159265358979323846) + 0.5;
    float v = acos(clamp(d.y, -1.0, 1.0)) / 3.14159265358979323846;
    return vec2(u, v);
}

// Renders Scene.Environment directly as the visible background: the ray from the camera
// through this fragment (vWorldPos sits on a large sphere enclosing the whole scene, so
// this direction is effectively the camera's view ray) looks up the same equirectangular
// environment map IBL reflections sample, rectangular-quadrature integrated against the
// CIE color-matching functions -> XYZ, same pattern as every other material's main().
void main() {
    float x = 0.0;
    float y = 0.0;
    float z = 0.0;

    if (uHasEnvironment) {
        vec3 direction = normalize(vWorldPos - uCameraPositionWorld);
        vec3 coeffs = textureLod(
            uEnvironmentRadiance,
            directionToEquirectangularUv(direction),
            0.0
        ).rgb;

        for (int band = 0; band < BAND_COUNT; ++band) {
            float bandX = 2.0 * (float(band) + 0.5) / float(BAND_COUNT) - 1.0;
            float radiance = sigmoidPolynomial(coeffs, bandX) * uEnvironmentIntensity;
            x += radiance * uXBar[band];
            y += radiance * uYBar[band];
            z += radiance * uZBar[band];
        }
    }

    FragXyz = vec4(x * uBandWidthNm, y * uBandWidthNm, z * uBandWidthNm, 1.0);
}

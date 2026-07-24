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
// SpectralShadingPass uploads exactly this many CMF/illuminant samples per array below,
// and Rendering.AtmosphereSkyTexture bakes exactly this many layers into uSkyRadiance.
#define BAND_COUNT 32

// Must match Rendering.SpectralShadingPass.MaxLights.
#define MAX_LIGHTS 4

// Must match Spectral.AtmosphereMedium.SunAngularRadiusRadians exactly -- both the CPU
// model and this shader need to agree on the sun's apparent size for the disk's radiance
// (irradiance / solid angle) to be physically consistent.
#define SUN_ANGULAR_RADIUS_RAD 0.004675

in vec3 vWorldPos;

out vec4 FragXyz;

// Globals every material family's fragment shader must accept -- uploaded once per draw
// call by SpectralShadingPass itself, not by the material (see Rendering.IMaterialFamily's
// "shading pipeline contract" doc comment). This shader is the one place Scene.Lights[0]'s
// *direct* irradiance (not a BRDF response to it) is rendered, for the visible sun disk.
uniform int uLightCount;
uniform vec3 uLightDirectionWorld[MAX_LIGHTS];
uniform float uIlluminant[MAX_LIGHTS][BAND_COUNT]; // DirectSunIrradiance, W.m^-2.nm^-1
uniform float uXBar[BAND_COUNT];
uniform float uYBar[BAND_COUNT];
uniform float uZBar[BAND_COUNT];
uniform float uBandWidthNm;
uniform vec3 uCameraPositionWorld;

// Rendering.AtmosphereSkyTexture's baked 128x64 equirectangular, 32-layer spectral sky --
// each layer already holds genuine per-band radiance, no sigmoid-coefficient decode needed.
uniform sampler2DArray uSkyRadiance;

// Rendering.AtmosphereSkyTexture.DirectionToUv, ported: u is the standard atan2-based
// longitude, matching Assets.EquirectangularMapping.DirectionToUv; v applies a
// horizon-biased latitude warp instead of that helper's uniform one -- see
// AtmosphereSkyTexture.DirectionToUv's doc comment for why (a uniform mapping at this
// texture's 64-row resolution put only ~2.8 degrees between the two texels straddling the
// horizon, where the baked radiance has a near-discontinuity -- GL_LINEAR then visibly
// smeared that into an artificial band). The CPU-side bake (atmosphere_sky_radiance.comp.glsl,
// its exact inverse) and this GPU-side sample must agree on which texel is which direction.
vec2 directionToSkyUv(vec3 d) {
    float u = atan(d.x, -d.z) / (2.0 * 3.14159265358979323846) + 0.5;
    float y = clamp(d.y, -1.0, 1.0);
    float elevation = asin(y); // +pi/2 zenith, -pi/2 nadir, 0 at the horizon
    float t = -elevation / (3.14159265358979323846 * 0.5); // -1 zenith .. 0 horizon .. +1 nadir
    float a = sign(t) * sqrt(abs(t));
    float v = 0.5 + 0.5 * a;
    return vec2(u, v);
}

// Renders the baked sky as the visible background (vWorldPos sits on a large sphere
// enclosing the whole scene, so the ray from the camera through this fragment is
// effectively the camera's view ray), plus a sun disk wherever the view direction falls
// within the sun's angular radius -- the disk's radiance is the already-physical direct
// solar irradiance divided by the sun's solid angle, dimensionally consistent with every
// other radiance value here (not an arbitrary display-only brightness constant).
void main() {
    vec3 direction = normalize(vWorldPos - uCameraPositionWorld);
    vec2 uv = directionToSkyUv(direction);

    bool onSunDisk = uLightCount > 0
        && dot(direction, normalize(uLightDirectionWorld[0])) > cos(2 * SUN_ANGULAR_RADIUS_RAD);
    float sunSolidAngle = 3.14159265358979323846 * SUN_ANGULAR_RADIUS_RAD * SUN_ANGULAR_RADIUS_RAD;

    float x = 0.0;
    float y = 0.0;
    float z = 0.0;
    for (int band = 0; band < BAND_COUNT; ++band) {
        float radiance = texture(uSkyRadiance, vec3(uv, float(band))).r;
        if (onSunDisk) {
          float width = 0.1;

          float falloff =
            smoothstep(cos((1.0 - width) * SUN_ANGULAR_RADIUS_RAD),
                       cos((1.0 + width) * SUN_ANGULAR_RADIUS_RAD),
                       dot(direction, normalize(uLightDirectionWorld[0])));
          
          radiance += uIlluminant[0][band] / sunSolidAngle * (1.0 - falloff);
        }
        x += radiance * uXBar[band];
        y += radiance * uYBar[band];
        z += radiance * uZBar[band];
    }

    FragXyz = vec4(x * uBandWidthNm, y * uBandWidthNm, z * uBandWidthNm, 1.0);
}

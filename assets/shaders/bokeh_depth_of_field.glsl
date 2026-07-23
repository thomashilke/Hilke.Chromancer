#pragma vertex
#version 460 core

void main() {
    vec2 pos = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    gl_Position = vec4(pos * 2.0 - 1.0, 0.0, 1.0);
}

#pragma fragment
#version 460 core

out vec4 FragColor;

uniform sampler2D uSceneColor; // dispersion_vignette.glsl's output: linear, HDR, vignetted, unexposed
uniform sampler2D uDepth;      // resolved hardware depth (SpectralShadingPass.DepthOutputKey)
uniform float uNear;           // Camera.NearPlane -- also equals the lens focal length in world units
uniform float uFar;            // Camera.FarPlane
uniform float uHalfFovYRadians;
uniform float uApertureDiameterWorld; // ThinLensCamera.ApertureDiameterMm, in world units
uniform float uFocusDistanceWorld;    // DepthOfField.FocusDistanceMm, in world units
uniform float uMaxBlurRadiusPixels;   // DepthOfField.MaxBlurRadiusPixels

const float GOLDEN_ANGLE = 2.39996323;
const float RAD_SCALE = 0.5; // smaller = nicer blur, larger = faster (voxagon.se's own tuning)

// Rendering.BokehDepthOfField.LinearizeDepth
float linearizeDepth(float hardwareDepth01) {
    float ndcZ = hardwareDepth01 * 2.0 - 1.0;
    return (2.0 * uNear * uFar) / (uFar + uNear - ndcZ * (uFar - uNear));
}

// Rendering.BokehDepthOfField.CircleOfConfusion + BlurRadiusPixels, fused: sensorHeightWorld
// is derived from uNear/uHalfFovYRadians rather than uploaded separately, since
// ThinLensCamera.FieldOfViewYRadians is itself defined as
// 2*atan(SensorHeightMm/(2*FocalLengthMm)) -- i.e. tan(uHalfFovYRadians) ==
// sensorHeightWorld/(2*uNear) already, the identical relationship in world units.
float blurRadiusPixels(float objectDistanceWorld) {
    float denominator = max(objectDistanceWorld * (uFocusDistanceWorld - uNear), 1e-6);
    float cocWorld = uApertureDiameterWorld * uNear
        * abs(objectDistanceWorld - uFocusDistanceWorld) / denominator;

    float sensorHeightWorld = 2.0 * uNear * tan(uHalfFovYRadians);
    float pixelsPerWorldUnitY = float(textureSize(uSceneColor, 0).y) / sensorHeightWorld;
    return min(0.5 * cocWorld * pixelsPerWorldUnitY, uMaxBlurRadiusPixels);
}

float sampleDepthWorld(vec2 uv) {
    return linearizeDepth(texture(uDepth, uv).r);
}

void main() {
    vec2 texSize = vec2(textureSize(uSceneColor, 0));
    vec2 uv = gl_FragCoord.xy / texSize;
    vec2 pixelSize = 1.0 / texSize;

    float centerDepth = sampleDepthWorld(uv);
    float centerRadius = blurRadiusPixels(centerDepth);
    vec3 color = texture(uSceneColor, uv).rgb;
    float total = 1.0;
    float radius = RAD_SCALE;

    // Scatter-as-gather spiral blend, per Dennis Gustafsson's "Bokeh depth of field in a
    // single pass" (voxagon.se, 2018): every contributing sample gets equal weight, and a
    // non-contributing sample instead blends in the CURRENT running average -- this is what
    // makes a sharp foreground correctly blur over an out-of-focus background (and vice
    // versa) without the dark-edge/streak artifacts of a naive weighted-average blur. The
    // loop always runs out to uMaxBlurRadiusPixels regardless of this pixel's OWN blur
    // radius (not just until radius < centerRadius): a nearby heavily out-of-focus sample
    // must still be allowed to bleed into an in-focus neighbor, which is the entire point
    // of the technique.
    for (float ang = 0.0; radius < uMaxBlurRadiusPixels; ang += GOLDEN_ANGLE) {
        vec2 tc = uv + vec2(cos(ang), sin(ang)) * pixelSize * radius;
        vec3 sampleColor = texture(uSceneColor, tc).rgb;
        float sampleDepth = sampleDepthWorld(tc);
        float sampleRadius = blurRadiusPixels(sampleDepth);
        // A background sample shouldn't blur over an in-focus foreground pixel more than
        // that foreground pixel's own blurriness allows -- clamp doubled per the article's
        // final tuned implementation (unphysical, but approximates the occluded information
        // behind a blurry foreground object).
        if (sampleDepth > centerDepth) {
            sampleRadius = clamp(sampleRadius, 0.0, centerRadius * 2.0);
        }
        float m = smoothstep(radius - 0.5, radius + 0.5, sampleRadius);
        color += mix(color / total, sampleColor, m);
        total += 1.0;
        radius += RAD_SCALE / radius;
    }

    FragColor = vec4(color / total, 1.0);
}

#pragma vertex
#version 460 core

void main() {
    // Fullscreen-covering triangle from gl_VertexID alone — no vertex buffer needed.
    // Vertices land at (-1,-1), (3,-1), (-1,3), which covers the whole clip-space quad.
    vec2 pos = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    gl_Position = vec4(pos * 2.0 - 1.0, 0.0, 1.0);
}

#pragma fragment
#version 460 core

out vec4 FragColor;

uniform sampler2D uSpectralXyz;
uniform float uExposure; // camera.Lens.SensorExposureGain(): aperture light-gathering
                          // factor (pi / (4 * N^2)) times exposure time * SensorSensitivity
uniform int uToneMapOperator; // matches Rendering.ToneMapOperator: 0 = Reinhard, 1 = Aces
uniform vec3 uChannelMagnification; // ThinLensCamera.RadialMagnification at R/G/B wavelengths
uniform float uHalfFovYRadians;
uniform float uAspect;

// Must mirror Rendering.SpectralResolve/ThinLensCamera/ToneMapping exactly (kept GL-free
// there for unit testing without a graphics context) -- see those types for the physical
// rationale. This is the *only* place values become "colors".
vec3 xyzToLinearSrgb(vec3 xyz) {
    return vec3(
         3.2406 * xyz.x - 1.5372 * xyz.y - 0.4986 * xyz.z,
        -0.9689 * xyz.x + 1.8758 * xyz.y + 0.0415 * xyz.z,
         0.0557 * xyz.x - 0.2040 * xyz.y + 1.0570 * xyz.z
    );
}

float oetfSrgbChannel(float linear) {
    float c = clamp(linear, 0.0, 1.0);
    return c <= 0.0031308 ? 12.92 * c : 1.055 * pow(c, 1.0 / 2.4) - 0.055;
}

// Rendering.ToneMapping.Reinhard: the classic global operator, L_d = L / (1 + L).
float toneMapReinhard(float luminance) {
    return luminance <= 0.0 ? 0.0 : luminance / (1.0 + luminance);
}

// Rendering.ToneMapping.Aces: Narkowicz's ACES filmic fit.
float toneMapAces(float luminance) {
    if (luminance <= 0.0) return 0.0;
    const float a = 2.51, b = 0.03, c = 2.43, d = 0.59, e = 0.14;
    float mapped = (luminance * (a * luminance + b)) / (luminance * (c * luminance + d) + e);
    return clamp(mapped, 0.0, 1.0);
}

float applyToneMap(float luminance, int op) {
    return op == 1 ? toneMapAces(luminance) : toneMapReinhard(luminance);
}

// Rendering.SpectralResolve.ApplyExposureAndToneMap + LinearSrgbFromXyz + OetfSrgb, fused
// for a single (already exposure/wavelength-scaled) XYZ sample: luminance-preserving tone
// map, then XYZ -> linear sRGB -> OETF.
vec3 resolveXyz(vec3 xyz, int op) {
    float luminance = xyz.y;
    if (luminance <= 0.0) return vec3(0.0);

    float mapped = applyToneMap(luminance, op);
    vec3 toneMapped = xyz * (mapped / luminance);
    vec3 linearSrgb = xyzToLinearSrgb(toneMapped);
    return vec3(
        oetfSrgbChannel(linearSrgb.r),
        oetfSrgbChannel(linearSrgb.g),
        oetfSrgbChannel(linearSrgb.b)
    );
}

// Field angle (radians, from the optical axis) of the ray through NDC point `ndc`, for the
// same vertical-FOV perspective projection SpectralShadingPass rasterized the scene with —
// tan(angle) grows linearly with NDC distance from center, scaled by the per-axis half-FOV
// tangent (ThinLensCamera.NaturalVignetting's cos^4 law is evaluated against this angle).
float fieldAngle(vec2 ndc) {
    float tanHalfFovY = tan(uHalfFovYRadians);
    vec2 tanAngle = ndc * vec2(uAspect * tanHalfFovY, tanHalfFovY);
    return atan(length(tanAngle));
}

// Rendering.ThinLensCamera.NaturalVignetting: natural (cos^4) radial illumination falloff,
// a *radiometric* (linear-light) quantity -- MUST be folded into the sample before tone
// mapping/the sRGB OETF (see resolveXyz), never multiplied onto the already display-encoded
// output; a gamma-encoded color isn't linear light, so scaling it doesn't correspond to
// reducing incident energy.
float naturalVignetting(float fieldAngleRadians) {
    float c = cos(fieldAngleRadians);
    float c2 = c * c;
    return c2 * c2;
}

void main() {
    ivec2 texSize = textureSize(uSpectralXyz, 0);
    vec2 uv = (gl_FragCoord.xy) / vec2(texSize);
    vec2 center = vec2(0.5);
    vec2 fromCenter = uv - center;

    // Natural (cos^4) radial vignetting from the un-warped field angle at this pixel --
    // computed once, shared by all three channel taps below (the physical sensor pixel's
    // field angle doesn't depend on which wavelength-shifted sample approximates dispersion).
    vec2 ndc = uv * 2.0 - 1.0;
    float vignette = naturalVignetting(fieldAngle(ndc));
    float gain = uExposure * vignette;

    // Thin-lens per-band dispersion, approximated as a 3-tap red/green/blue radial warp
    // (see the SpectralResolvePass doc comment): each channel samples the accumulated XYZ
    // texture as if that wavelength's effective focal length had been used, so off-axis
    // points land at a slightly different pixel per channel while the design-wavelength
    // channel (magnification ~1) stays put.
    vec3 xyzR = texture(uSpectralXyz, center + fromCenter * uChannelMagnification.r).rgb;
    vec3 xyzG = texture(uSpectralXyz, center + fromCenter * uChannelMagnification.g).rgb;
    vec3 xyzB = texture(uSpectralXyz, center + fromCenter * uChannelMagnification.b).rgb;

    // Exposure + vignetting (both radiometric, linear-light gain) fold into the sample
    // before resolveXyz's tone-map -> sRGB -> OETF chain -- never after.
    vec3 srgbR = resolveXyz(xyzR * gain, uToneMapOperator);
    vec3 srgbG = resolveXyz(xyzG * gain, uToneMapOperator);
    vec3 srgbB = resolveXyz(xyzB * gain, uToneMapOperator);
    vec3 srgb = vec3(srgbR.r, srgbG.g, srgbB.b);

    FragColor = vec4(srgb, 1.0);
}

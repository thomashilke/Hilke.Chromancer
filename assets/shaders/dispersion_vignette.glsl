#pragma vertex
#version 460 core

void main() {
    // Fullscreen-covering triangle from gl_VertexID alone -- same trick as every fullscreen
    // pass in this codebase (see sensor_resolve.glsl, bokeh_depth_of_field.glsl,
    // luminance_log.glsl).
    vec2 pos = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    gl_Position = vec4(pos * 2.0 - 1.0, 0.0, 1.0);
}

#pragma fragment
#version 460 core

out vec4 FragColor;

uniform sampler2D uSpectralXyz;
uniform vec3 uChannelMagnification; // ThinLensCamera.RadialMagnification at R/G/B wavelengths
uniform float uHalfFovYRadians;
uniform float uAspect;

// Must mirror Rendering.SpectralResolve.LinearSrgbFromXyz exactly.
vec3 xyzToLinearSrgb(vec3 xyz) {
    return vec3(
         3.2406 * xyz.x - 1.5372 * xyz.y - 0.4986 * xyz.z,
        -0.9689 * xyz.x + 1.8758 * xyz.y + 0.0415 * xyz.z,
         0.0557 * xyz.x - 0.2040 * xyz.y + 1.0570 * xyz.z
    );
}

// Field angle (radians, from the optical axis) of the ray through NDC point `ndc` -- see
// Rendering.CameraMath.CreatePerspectiveGL's perspective projection.
float fieldAngle(vec2 ndc) {
    float tanHalfFovY = tan(uHalfFovYRadians);
    vec2 tanAngle = ndc * vec2(uAspect * tanHalfFovY, tanHalfFovY);
    return atan(length(tanAngle));
}

// Rendering.ThinLensCamera.NaturalVignetting: natural (cos^4) radial illumination falloff --
// a radiometric quantity, folded in before CameraOpticsPass's bokeh blur and SensorPass's
// tone map (never after -- see NaturalVignetting's doc comment).
float naturalVignetting(float fieldAngleRadians) {
    float c = cos(fieldAngleRadians);
    float c2 = c * c;
    return c2 * c2;
}

void main() {
    ivec2 texSize = textureSize(uSpectralXyz, 0);
    vec2 uv = gl_FragCoord.xy / vec2(texSize);
    vec2 center = vec2(0.5);
    vec2 fromCenter = uv - center;
    vec2 ndc = uv * 2.0 - 1.0;

    float vignette = naturalVignetting(fieldAngle(ndc));

    // Thin-lens per-band dispersion, approximated as a 3-tap red/green/blue radial warp:
    // each channel samples the accumulated XYZ texture as if that wavelength's effective
    // focal length had been used, so off-axis points land at a slightly different pixel per
    // channel while the design-wavelength channel (magnification ~1) stays put.
    vec3 xyzR = texture(uSpectralXyz, center + fromCenter * uChannelMagnification.r).rgb;
    vec3 xyzG = texture(uSpectralXyz, center + fromCenter * uChannelMagnification.g).rgb;
    vec3 xyzB = texture(uSpectralXyz, center + fromCenter * uChannelMagnification.b).rgb;

    vec3 linearR = xyzToLinearSrgb(xyzR);
    vec3 linearG = xyzToLinearSrgb(xyzG);
    vec3 linearB = xyzToLinearSrgb(xyzB);
    vec3 linearRgb = vec3(linearR.r, linearG.g, linearB.b) * vignette;

    // Deliberately unclamped: this is HDR, un-exposed, un-tonemapped linear light, read by
    // CameraOpticsPass's own bokeh stage and later SensorPass -- clamping happens only at
    // SensorPass's very end, right before the fixed-point framebuffer.
    FragColor = vec4(linearRgb, 1.0);
}

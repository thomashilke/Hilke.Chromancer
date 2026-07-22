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
uniform float uSensorNoiseAmount; // ThinLensCamera.SensorNoiseAmount: photon shot-noise
                                   // coefficient, sigma = amount * sqrt(signal); 0 = ideal
                                   // noiseless sensor
uniform float uDitherAmount; // SpectralResolve.DefaultDitherAmount: dither amplitude in
                              // display-code units (1/255 for an 8-bit UNORM framebuffer)
uniform float uFrameSeed; // accumulated elapsed seconds (SpectralResolvePass), so the
                           // per-pixel hash-based noise/dither draws below change every
                           // frame instead of a static pattern

// Cheap 3D -> [0, 1) hash (Dave Hoskins' hash13) -- used only to derive independent-looking
// pseudorandom uniforms per pixel/channel/frame for the sensor-noise and dither draws
// below; no statistical rigor needed, just fast and visually decorrelated.
float hash13(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.yzx + 33.33);
    return fract((p.x + p.y) * p.z);
}

// Box-Muller: turns two independent U(0,1) draws into one N(0,1) draw, feeding
// Rendering.SpectralResolve.ApplySensorNoise's caller-supplied standard-normal parameter.
float gaussianFromUniforms(vec2 u) {
    float r = sqrt(-2.0 * log(max(u.x, 1e-6)));
    return r * cos(6.283185307179586 * u.y);
}

// Rendering.SpectralResolve.ApplySensorNoise: photon shot noise, sigma = amount *
// sqrt(signal), added to luminance and rescaled uniformly across XYZ (chromaticity of a
// single sample stays fixed; the three dispersion taps in main() each pass their own
// independent standardNormalSample, so the *combined* three-tap output still carries
// per-channel color noise).
vec3 applySensorNoise(vec3 xyz, float amount, float standardNormalSample) {
    if (amount <= 0.0 || xyz.y <= 0.0) return xyz;
    float sigma = amount * sqrt(xyz.y);
    float noisyLuminance = max(xyz.y + sigma * standardNormalSample, 0.0);
    return xyz * (noisyLuminance / xyz.y);
}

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

// Rendering.SpectralResolve.ApplyExposureAndToneMap (sensor noise + tone map) fused with
// LinearSrgbFromXyz + OetfSrgb, for a single (already exposure/wavelength-scaled) XYZ
// sample: photon shot noise, then luminance-preserving tone map, then XYZ -> linear sRGB
// -> OETF.
vec3 resolveXyz(vec3 xyz, int op, float noiseAmount, float standardNormalSample) {
    xyz = applySensorNoise(xyz, noiseAmount, standardNormalSample);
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
    // before resolveXyz's sensor-noise -> tone-map -> sRGB -> OETF chain -- never after.
    // Each tap gets its own independent standard-normal draw (Box-Muller over two
    // hash13-derived uniforms, salted per channel and by uFrameSeed) so the combined
    // red/green/blue output carries per-channel color noise, not just brightness noise.
    float noiseR = gaussianFromUniforms(vec2(
        hash13(vec3(gl_FragCoord.xy, uFrameSeed)),
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 11.0))
    ));
    float noiseG = gaussianFromUniforms(vec2(
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 22.0)),
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 33.0))
    ));
    float noiseB = gaussianFromUniforms(vec2(
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 44.0)),
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 55.0))
    ));
    vec3 srgbR = resolveXyz(xyzR * gain, uToneMapOperator, uSensorNoiseAmount, noiseR);
    vec3 srgbG = resolveXyz(xyzG * gain, uToneMapOperator, uSensorNoiseAmount, noiseG);
    vec3 srgbB = resolveXyz(xyzB * gain, uToneMapOperator, uSensorNoiseAmount, noiseB);
    vec3 srgb = vec3(srgbR.r, srgbG.g, srgbB.b);

    // Rendering.SpectralResolve.Dither: an ordered-dither offset applied last, right
    // before the OETF-encoded color is quantized to the framebuffer -- breaks up the
    // banding a smooth tone-mapped gradient would otherwise show once collapsed to a
    // shallow fixed bit depth (see Dither's doc comment).
    vec3 ditherUniform = vec3(
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 66.0)),
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 77.0)),
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 88.0))
    );
    srgb = clamp(srgb + (ditherUniform - 0.5) * uDitherAmount, 0.0, 1.0);

    FragColor = vec4(srgb, 1.0);
}

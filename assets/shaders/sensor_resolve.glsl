#pragma vertex
#version 460 core

void main() {
    vec2 pos = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    gl_Position = vec4(pos * 2.0 - 1.0, 0.0, 1.0);
}

#pragma fragment
#version 460 core

out vec4 FragColor;

uniform sampler2D uSceneColor; // CameraOpticsPass output: linear, HDR, vignetted/blurred, unexposed
uniform float uExposure;
uniform int uToneMapOperator; // matches Rendering.ToneMapOperator: 0 = Reinhard, 1 = Aces
uniform float uSensorNoiseAmount;
uniform float uDitherAmount;
uniform float uFrameSeed;

float hash13(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.yzx + 33.33);
    return fract((p.x + p.y) * p.z);
}

float gaussianFromUniforms(vec2 u) {
    float r = sqrt(-2.0 * log(max(u.x, 1e-6)));
    return r * cos(6.283185307179586 * u.y);
}

// Rendering.SensorResolve.ApplyChannelShotNoise: independent photon shot noise per channel
// (one photosite each), sigma = amount * sqrt(channel).
float applyChannelShotNoise(float channel, float amount, float standardNormalSample) {
    if (amount <= 0.0 || channel <= 0.0) return channel;
    float sigma = amount * sqrt(channel);
    return max(channel + sigma * standardNormalSample, 0.0);
}

// Rendering.SensorResolve.Luminance -- the same Rec.709/CIE-Y weights as
// dispersion_vignette.glsl's xyzToLinearSrgb's middle row.
float luminance(vec3 rgb) {
    return dot(rgb, vec3(0.2126, 0.7152, 0.0722));
}

float toneMapReinhard(float l) { return l <= 0.0 ? 0.0 : l / (1.0 + l); }

float toneMapAces(float l) {
    if (l <= 0.0) return 0.0;
    const float a = 2.51, b = 0.03, c = 2.43, d = 0.59, e = 0.14;
    float mapped = (l * (a * l + b)) / (l * (c * l + d) + e);
    return clamp(mapped, 0.0, 1.0);
}

float applyToneMap(float l, int op) { return op == 1 ? toneMapAces(l) : toneMapReinhard(l); }

float oetfSrgbChannel(float linear) {
    float c = clamp(linear, 0.0, 1.0);
    return c <= 0.0031308 ? 12.92 * c : 1.055 * pow(c, 1.0 / 2.4) - 0.055;
}

void main() {
    ivec2 texSize = textureSize(uSceneColor, 0);
    vec2 uv = gl_FragCoord.xy / vec2(texSize);
    vec3 linearRgb = texture(uSceneColor, uv).rgb * uExposure;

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
    vec3 noisyRgb = vec3(
        applyChannelShotNoise(linearRgb.r, uSensorNoiseAmount, noiseR),
        applyChannelShotNoise(linearRgb.g, uSensorNoiseAmount, noiseG),
        applyChannelShotNoise(linearRgb.b, uSensorNoiseAmount, noiseB)
    );

    float l = luminance(noisyRgb);
    vec3 srgb;
    if (l <= 0.0) {
        srgb = vec3(0.0);
    } else {
        float mapped = applyToneMap(l, uToneMapOperator);
        vec3 toneMapped = noisyRgb * (mapped / l);
        srgb = vec3(
            oetfSrgbChannel(toneMapped.r),
            oetfSrgbChannel(toneMapped.g),
            oetfSrgbChannel(toneMapped.b)
        );
    }

    // Rendering.SpectralResolve.Dither: an ordered-dither offset applied last, right before
    // the OETF-encoded color is quantized to the framebuffer.
    vec3 ditherUniform = vec3(
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 66.0)),
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 77.0)),
        hash13(vec3(gl_FragCoord.xy, uFrameSeed + 88.0))
    );
    srgb = clamp(srgb + (ditherUniform - 0.5) * uDitherAmount, 0.0, 1.0);

    FragColor = vec4(srgb, 1.0);
}

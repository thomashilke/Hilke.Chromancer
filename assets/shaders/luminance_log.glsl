#pragma vertex
#version 460 core

void main() {
    // Fullscreen-covering triangle from gl_VertexID alone -- same trick as every
    // fullscreen pass in this codebase (see sensor_resolve.glsl, dispersion_vignette.glsl,
    // bokeh_depth_of_field.glsl).
    vec2 pos = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    gl_Position = vec4(pos * 2.0 - 1.0, 0.0, 1.0);
}

#pragma fragment
#version 460 core

// Writes log(luminance) per pixel into a single-channel R32F target -- AutoExposurePass
// then mip-generates this target and reads back the smallest (1x1) level, exponentiating
// the result to recover the frame's log-average ("key value") luminance, Reinhard et al.
// 2002's own metering technique (see Rendering.ToneMapping's doc comment) -- robust to a
// few very bright pixels (the sun disk, a large bright sky) dominating a plain arithmetic
// mean the way SpectralShadingPass's raw XYZ buffer would if mip-averaged directly.
out float FragLogLuminance;

uniform sampler2D uSpectralXyz;

void main() {
    ivec2 texSize = textureSize(uSpectralXyz, 0);
    vec2 uv = gl_FragCoord.xy / vec2(texSize);
    float luminance = texture(uSpectralXyz, uv).g; // FragXyz.g holds CIE Y
    FragLogLuminance = log(max(luminance, 1e-6));
}

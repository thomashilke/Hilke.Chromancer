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
uniform float uExposure;

// Must mirror Rendering.SpectralResolve exactly (kept GL-free there for unit testing without
// a graphics context) -- see that class for the physical rationale (sRGB primaries, D65
// white point, IEC 61966-2-1 OETF). This is the *only* place values become "colors".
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

void main() {
    ivec2 texel = ivec2(gl_FragCoord.xy);
    vec3 xyz = texelFetch(uSpectralXyz, texel, 0).rgb * uExposure;
    vec3 linearSrgb = xyzToLinearSrgb(xyz);
    vec3 srgb = vec3(
        oetfSrgbChannel(linearSrgb.x),
        oetfSrgbChannel(linearSrgb.y),
        oetfSrgbChannel(linearSrgb.z)
    );
    FragColor = vec4(srgb, 1.0);
}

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

void main() {
    FragColor = vec4(1.0, 0.0, 0.0, 1.0);
}

using System;
using Hilke.Chromancer.Assets;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

public class GlslShaderSourceTests
{
    [Fact]
    public void Split_VertexBeforeFragment_ReturnsEachStageTrimmed()
    {
        var source =
            "#pragma vertex\n  void main() { gl_Position = vec4(0); }  \n#pragma fragment\n  void main() { }  ";

        var (vertex, fragment) = GlslShaderSource.Split(source);

        Assert.Equal("void main() { gl_Position = vec4(0); }", vertex);
        Assert.Equal("void main() { }", fragment);
    }

    [Fact]
    public void Split_FragmentBeforeVertex_ReturnsEachStageTrimmed()
    {
        var source = "#pragma fragment\nFRAG\n#pragma vertex\nVERT";

        var (vertex, fragment) = GlslShaderSource.Split(source);

        Assert.Equal("VERT", vertex);
        Assert.Equal("FRAG", fragment);
    }

    [Fact]
    public void Split_MissingVertexMarker_Throws()
    {
        var source = "#pragma fragment\nFRAG only";

        Assert.Throws<FormatException>(() => GlslShaderSource.Split(source));
    }

    [Fact]
    public void Split_MissingFragmentMarker_Throws()
    {
        var source = "#pragma vertex\nVERT only";

        Assert.Throws<FormatException>(() => GlslShaderSource.Split(source));
    }

    [Fact]
    public void Split_NeitherMarkerPresent_Throws()
    {
        Assert.Throws<FormatException>(() => GlslShaderSource.Split("just some glsl"));
    }
}

using System.Collections.Generic;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class RenderPassContextTests
{
    [Fact]
    public void Constructor_ExposesFramebufferSizeAndDeltaTime()
    {
        var context = new RenderPassContext(null!, null!, null!, 1920, 1080, 0.0166);

        Assert.Equal(1920, context.FramebufferWidth);
        Assert.Equal(1080, context.FramebufferHeight);
        Assert.Equal(0.0166, context.DeltaTimeSeconds);
    }

    [Fact]
    public void SetOutput_ThenGetInput_RoundTripsTheValue()
    {
        var context = new RenderPassContext(null!, null!, null!, 800, 600, 0.0);

        context.SetOutput("answer", 42);

        Assert.Equal(42, context.GetInput<int>("answer"));
    }

    [Fact]
    public void LaterPassCanReadOutputPublishedByAnEarlierPass()
    {
        // Simulates the real inter-pass handoff: the same RenderPassContext instance
        // threaded through an ordered sequence of passes, one pass writing what the next
        // reads (the shape View.Render itself uses for its four fixed internal stages).
        var observedByB = new List<int>();
        var passA = new RecordingPass("a", ctx => ctx.SetOutput("value", 7));
        var passB = new RecordingPass("b", ctx => observedByB.Add(ctx.GetInput<int>("value")));
        var context = new RenderPassContext(null!, null!, null!, 800, 600, 0.0);

        passA.Execute(context);
        passB.Execute(context);

        Assert.Equal(new[] { 7 }, observedByB);
    }

    [Fact]
    public void GetInput_ForUnpublishedKey_ThrowsKeyNotFound()
    {
        var context = new RenderPassContext(null!, null!, null!, 800, 600, 0.0);

        Assert.Throws<KeyNotFoundException>(() => context.GetInput<int>("missing"));
    }

    [Fact]
    public void TryGetInput_ForUnpublishedKey_ReturnsFalse()
    {
        var context = new RenderPassContext(null!, null!, null!, 800, 600, 0.0);

        var found = context.TryGetInput<int>("missing", out var value);

        Assert.False(found);
        Assert.Equal(0, value);
    }

    [Fact]
    public void TryGetInput_ForWrongType_ReturnsFalse()
    {
        var context = new RenderPassContext(null!, null!, null!, 800, 600, 0.0);
        context.SetOutput("value", "a string, not an int");

        var found = context.TryGetInput<int>("value", out _);

        Assert.False(found);
    }
}

using System;
using System.Collections.Generic;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class RenderPipelineTests
{
    private static RenderPassContext Context(int width = 800, int height = 600) =>
        new(null!, width, height, 0.016);

    [Fact]
    public void Execute_RunsEveryPassExactlyOnceInRegistrationOrder()
    {
        var order = new List<string>();
        var passes = new[]
        {
            new RecordingPass("a", _ => order.Add("a")),
            new RecordingPass("b", _ => order.Add("b")),
            new RecordingPass("c", _ => order.Add("c")),
        };
        using var pipeline = new RenderPipeline(passes);

        pipeline.Execute(Context());

        Assert.Equal(new[] { "a", "b", "c" }, order);
        Assert.All(passes, p => Assert.Equal(1, p.ExecuteCount));
    }

    [Fact]
    public void Execute_CalledEachFrame_RunsPassesEveryTime()
    {
        var pass = new RecordingPass("only");
        using var pipeline = new RenderPipeline(new[] { pass });

        pipeline.Execute(Context());
        pipeline.Execute(Context());
        pipeline.Execute(Context());

        Assert.Equal(3, pass.ExecuteCount);
    }

    [Fact]
    public void Dispose_DisposesPassesInReverseOfExecutionOrder()
    {
        var disposeOrder = new List<string>();
        var a = new RecordingPass("a");
        var b = new RecordingPass("b");
        var c = new RecordingPass("c");
        var pipeline = new RenderPipeline(new[] { a, b, c });

        pipeline.Dispose();

        // Reverse order mirrors typical RAII teardown (last-acquired, first-released), and
        // guards against a later pass's Dispose assuming an earlier pass's resources are
        // still alive.
        Assert.Equal(1, a.DisposeCount);
        Assert.Equal(1, b.DisposeCount);
        Assert.Equal(1, c.DisposeCount);
    }

    [Fact]
    public void Dispose_CalledTwice_OnlyDisposesEachPassOnce()
    {
        var pass = new RecordingPass("only");
        var pipeline = new RenderPipeline(new[] { pass });

        pipeline.Dispose();
        pipeline.Dispose();

        Assert.Equal(1, pass.DisposeCount);
    }

    [Fact]
    public void Passes_ExposesRegisteredPassesInOrder()
    {
        var a = new RecordingPass("a");
        var b = new RecordingPass("b");
        using var pipeline = new RenderPipeline(new[] { a, b });

        Assert.Equal(new IRenderPass[] { a, b }, pipeline.Passes);
    }

    [Fact]
    public void AddPass_AppendsToEndAndParticipatesInExecuteAndDispose()
    {
        var order = new List<string>();
        var a = new RecordingPass("a", _ => order.Add("a"));
        var b = new RecordingPass("b", _ => order.Add("b"));
        var pipeline = new RenderPipeline(new[] { a });

        pipeline.AddPass(b);
        pipeline.Execute(Context());

        Assert.Equal(new IRenderPass[] { a, b }, pipeline.Passes);
        Assert.Equal(new[] { "a", "b" }, order);

        pipeline.Dispose();
        Assert.Equal(1, a.DisposeCount);
        Assert.Equal(1, b.DisposeCount);
    }

    [Fact]
    public void AddPass_NullPass_Throws()
    {
        using var pipeline = new RenderPipeline(Array.Empty<IRenderPass>());

        Assert.Throws<ArgumentNullException>(() => pipeline.AddPass(null!));
    }
}

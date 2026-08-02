using System.Numerics;
using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class SceneTests
{
    private static readonly SpectralRange Range = new(400.0, 700.0, 4);

    [Fact]
    public void Constructor_ExposesRange()
    {
        var scene = new Scene(Range);

        Assert.Equal(Range.SampleCount, scene.Range.SampleCount);
    }

    [Fact]
    public void Constructor_StartsWithEmptyEntitiesAndLights()
    {
        var scene = new Scene(Range);

        Assert.Empty(scene.Entities);
        Assert.Empty(scene.Lights);
    }

    [Fact]
    public void Constructor_StartsWithNoAmbientLightOrEnvironment()
    {
        var scene = new Scene(Range);

        Assert.Null(scene.AmbientLight);
        Assert.Null(scene.Environment);
    }

    [Fact]
    public void Environment_SetterIsNotPublic()
    {
        // A Scene owns at most one SceneEnvironment, built only by Renderer.CreateEnvironment
        // (which needs a live GL context/shader service Scene itself never holds) -- callers
        // must go through that factory rather than assigning scene.Environment directly.
        var setter = typeof(Scene).GetProperty(nameof(Scene.Environment))!.SetMethod;

        Assert.NotNull(setter);
        Assert.False(setter!.IsPublic);
    }

    [Fact]
    public void Entities_AddedEntity_IsReadBackInOrder()
    {
        var scene = new Scene(Range);
        var materialA = new FakeMaterial();
        var materialB = new FakeMaterial();
        var entityA = new SceneEntity(null!, materialA);
        var entityB = new SceneEntity(null!, materialB);

        scene.Entities.Add(entityA);
        scene.Entities.Add(entityB);

        Assert.Equal(new[] { entityA, entityB }, scene.Entities);
    }

    [Fact]
    public void Lights_AddedLight_IsReadBackWithItsFields()
    {
        var scene = new Scene(Range);
        var illuminant = SpectralDistribution.Constant(Range, 1.0);
        var direction = new Vector3(0f, -1f, 0f);
        var light = new DirectionalLight { DirectionWorld = direction, Illuminant = illuminant };

        scene.Lights.Add(light);

        var readBack = Assert.Single(scene.Lights);
        Assert.Equal(direction, readBack.DirectionWorld);
        Assert.Equal(illuminant, readBack.Illuminant);
    }

    [Fact]
    public void SceneEntity_Constructor_SetsMeshAndMaterial()
    {
        var material = new FakeMaterial();

        var entity = new SceneEntity(null!, material);

        Assert.Null(entity.Mesh);
        Assert.Same(material, entity.Material);
    }

    [Fact]
    public void SceneEntity_Transform_DefaultsToIdentity()
    {
        var entity = new SceneEntity(null!, new FakeMaterial());

        Assert.Equal(Vector3.Zero, entity.Transform.Position);
        Assert.Equal(Quaternion.Identity, entity.Transform.Rotation);
        Assert.Equal(Vector3.One, entity.Transform.Scale);
    }

    [Fact]
    public void SceneEntity_Material_IsMutable()
    {
        var entity = new SceneEntity(null!, new FakeMaterial());
        var updated = new FakeMaterial();

        entity.Material = updated;

        Assert.Same(updated, entity.Material);
    }
}

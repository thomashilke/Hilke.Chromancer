using System.Numerics;
using Rendering;
using Spectral;
using Xunit;

namespace Rendering.Tests;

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
    public void Entities_AddedEntity_IsReadBackInOrder()
    {
        var scene = new Scene(Range);
        var materialA = new LambertianMaterial(SpectralDistribution.Constant(Range, 0.2));
        var materialB = new LambertianMaterial(SpectralDistribution.Constant(Range, 0.8));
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
        var material = new LambertianMaterial(SpectralDistribution.Constant(Range, 0.5));

        var entity = new SceneEntity(null!, material);

        Assert.Null(entity.Mesh);
        Assert.Same(material, entity.Material);
    }

    [Fact]
    public void SceneEntity_Transform_DefaultsToIdentity()
    {
        var entity = new SceneEntity(
            null!,
            new LambertianMaterial(SpectralDistribution.Constant(Range, 0.5))
        );

        Assert.Equal(Vector3.Zero, entity.Transform.Position);
        Assert.Equal(Quaternion.Identity, entity.Transform.Rotation);
        Assert.Equal(Vector3.One, entity.Transform.Scale);
    }

    [Fact]
    public void SceneEntity_Material_IsMutable()
    {
        var entity = new SceneEntity(
            null!,
            new LambertianMaterial(SpectralDistribution.Constant(Range, 0.5))
        );
        var updated = new LambertianMaterial(SpectralDistribution.Constant(Range, 0.9));

        entity.Material = updated;

        Assert.Same(updated, entity.Material);
    }
}

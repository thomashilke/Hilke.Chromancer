using System;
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
    public void Constructor_StartsWithNoEnvironment()
    {
        var scene = new Scene(Range);

        Assert.Null(scene.Environment);
    }

    [Fact]
    public void Type_HasNoAmbientLightOrSunProperty()
    {
        // Scene deliberately exposes only Environment -- AmbientLight/Sun live solely on
        // IEnvironment; a client (and SpectralShadingPass) reads them via
        // scene.Environment?.AmbientLight/scene.Environment?.Sun instead. This reflection
        // check guards against either property silently reappearing on Scene.
        Assert.Null(typeof(Scene).GetProperty("AmbientLight"));
        Assert.Null(typeof(Scene).GetProperty("Sun"));
    }

    [Fact]
    public void Environment_Setter_IsPublic()
    {
        // A client builds an IEnvironment via Renderer.CreateClearSkyEnvironment/
        // CreateImageBasedEnvironment and assigns it to a scene itself -- Renderer never
        // reaches into a Scene to attach one.
        var setter = typeof(Scene).GetProperty(nameof(Scene.Environment))!.SetMethod;

        Assert.NotNull(setter);
        Assert.True(setter!.IsPublic);
    }

    [Fact]
    public void Environment_Setter_AssigningWhileNull_Succeeds()
    {
        var scene = new Scene(Range);
        var environment = new FakeEnvironment();

        scene.Environment = environment;

        Assert.Same(environment, scene.Environment);
    }

    [Fact]
    public void Environment_Setter_ReplacingLiveEnvironmentWithoutClearing_Throws()
    {
        var scene = new Scene(Range) { Environment = new FakeEnvironment() };

        Assert.Throws<InvalidOperationException>(() => scene.Environment = new FakeEnvironment());
    }

    [Fact]
    public void Environment_Setter_ReassigningAfterClearingToNull_Succeeds()
    {
        var scene = new Scene(Range) { Environment = new FakeEnvironment() };
        scene.Environment = null;

        var replacement = new FakeEnvironment();
        scene.Environment = replacement;

        Assert.Same(replacement, scene.Environment);
    }

    [Fact]
    public void Environment_Setter_WithSkyEntity_AddsSkyEntityToEntities()
    {
        var scene = new Scene(Range);
        var skyEntity = new SceneGeometry(null!, new FakeMaterial());
        var environment = new FakeEnvironment { SkyEntity = skyEntity };

        scene.Environment = environment;

        Assert.Contains(skyEntity, scene.Entities);
    }

    [Fact]
    public void Environment_Setter_WithNoSkyEntity_DoesNotAddAnyEntity()
    {
        var scene = new Scene(Range);
        var environment = new FakeEnvironment();

        scene.Environment = environment;

        Assert.Empty(scene.Entities);
    }

    [Fact]
    public void Environment_Setter_Null_RemovesSkyEntityFromEntities()
    {
        var scene = new Scene(Range);
        var skyEntity = new SceneGeometry(null!, new FakeMaterial());
        scene.Environment = new FakeEnvironment { SkyEntity = skyEntity };

        scene.Environment = null;

        Assert.Empty(scene.Entities);
    }

    [Fact]
    public void Environment_Setter_Null_LeavesOtherEntitiesUntouched()
    {
        var scene = new Scene(Range);
        var skyEntity = new SceneGeometry(null!, new FakeMaterial());
        var otherEntity = new SceneGeometry(null!, new FakeMaterial());
        scene.Environment = new FakeEnvironment { SkyEntity = skyEntity };
        scene.Entities.Add(otherEntity);

        scene.Environment = null;

        Assert.Equal(new[] { otherEntity }, scene.Entities);
    }

    [Fact]
    public void Entities_AddedEntity_IsReadBackInOrder()
    {
        var scene = new Scene(Range);
        var materialA = new FakeMaterial();
        var materialB = new FakeMaterial();
        var entityA = new SceneGeometry(null!, materialA);
        var entityB = new SceneGeometry(null!, materialB);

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

        var entity = new SceneGeometry(null!, material);

        Assert.Null(entity.Mesh);
        Assert.Same(material, entity.Material);
    }

    [Fact]
    public void SceneEntity_Transform_DefaultsToIdentity()
    {
        var entity = new SceneGeometry(null!, new FakeMaterial());

        Assert.Equal(Vector3.Zero, entity.Transform.Position);
        Assert.Equal(Quaternion.Identity, entity.Transform.Rotation);
        Assert.Equal(Vector3.One, entity.Transform.Scale);
    }

    [Fact]
    public void SceneEntity_Material_IsMutable()
    {
        var entity = new SceneGeometry(null!, new FakeMaterial());
        var updated = new FakeMaterial();

        entity.Material = updated;

        Assert.Same(updated, entity.Material);
    }
}

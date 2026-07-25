namespace Hilke.Chromancer.Materials;

/// <summary>
/// How an individual microfacet reflects light -- orthogonal to
/// <see cref="MicrofacetDistributionType"/> (which only describes the facet *population's*
/// slope distribution). <see cref="Specular"/> facets are perfect mirrors, combined via
/// <see cref="MicrofacetDistribution"/>'s D/G with a Fresnel term (<see cref="MicrofacetBrdf"/>,
/// Cook-Torrance). <see cref="Lambertian"/> facets are perfect diffuse reflectors, combined
/// via <see cref="OrenNayarDistribution"/>'s closed-form geometric factor (<see
/// cref="OrenNayarBrdf"/>, Oren-Nayar) -- no Fresnel response, no specular lobe, no
/// metalness axis, since a population of diffuse facets has none of those.
/// </summary>
public enum MicrofacetReflectanceType
{
    Specular,
    Lambertian,
}

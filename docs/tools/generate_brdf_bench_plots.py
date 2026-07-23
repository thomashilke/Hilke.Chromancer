#!/usr/bin/env python3
"""Regenerates the BRDF-bench documentation section from BrdfBench's JSON export.

Input:  a BrdfBenchReport JSON file (see src/BrdfBench/BrdfBenchReport.cs), produced by
        `dotnet run --project src/BrdfBench -- <merlDir> --json <path>`.
Output, under the given docs/ directory:
  - images/brdf-bench/<slug>.svg              roughness-sweep deviation plot per material
  - images/brdf-bench/<slug>-directional.svg  principal-plane deviation plot per material,
                                               at that material's best-fit roughness
  - articles/brdf-bench/<slug>.md     one page per material (plots + full data table)
  - articles/brdf-bench/index.md      overview table + links
  - articles/brdf-bench/toc.yml       nested docfx TOC for the section

Every file this script writes is fully regenerated from the JSON on each run (existing
files under the three output directories above are first removed) -- nothing here is
meant to be hand-edited afterwards. docs/articles/toc.yml's own top-level "BRDF Bench"
entry is NOT touched by this script; it's a static, one-time link into
articles/brdf-bench/toc.yml.
"""

from __future__ import annotations

import argparse
import json
import shutil
from dataclasses import dataclass
from pathlib import Path

import matplotlib

matplotlib.use("svg")
import matplotlib.pyplot as plt

# Metrics plotted on the shared log-scale "render/BRDF deviation" axis, in a fixed,
# documented order -- every material that has the metric gets the same color/label.
DEVIATION_METRICS: list[tuple[str, str]] = [
    ("RgbBaseColorShaderRmse", "RGB base color, shader"),
    ("IorBaseColorShaderRmse", "IOR base color, shader"),
    ("BrdfRmse", "raw BRDF (MicrofacetBrdf)"),
    ("MicrofacetRenderRmse", "MicrofacetBrdf, rendered"),
]


@dataclass
class Row:
    roughness: float
    metrics: dict[str, float | None]


@dataclass
class PrincipalPlaneSample:
    angle_deg: float
    merl: float
    shader_mirror: float
    physically_exact: float | None


@dataclass
class PrincipalPlaneSweep:
    incident_elevation_deg: float
    samples: list[PrincipalPlaneSample]


@dataclass
class Material:
    name: str
    merl_file_name: str
    has_ior: bool
    rows: list[Row]
    best_metric_name: str | None
    best_roughness: float | None
    best_metric_value: float | None
    principal_planes: list[PrincipalPlaneSweep]

    @property
    def slug(self) -> str:
        return Path(self.merl_file_name).stem


def load_report(path: Path) -> tuple[str, list[float], list[Material]]:
    data = json.loads(path.read_text(encoding="utf-8"))
    materials = [
        Material(
            name=m["Name"],
            merl_file_name=m["MerlFileName"],
            has_ior=m["HasIor"],
            rows=[
                Row(
                    roughness=r["Roughness"],
                    metrics={
                        "RgbBaseColorShaderRmse": r["RgbBaseColorShaderRmse"],
                        "BrdfRmse": r["BrdfRmse"],
                        "LowRmse": r["LowRmse"],
                        "IorBaseColorShaderRmse": r["IorBaseColorShaderRmse"],
                        "MicrofacetRenderRmse": r["MicrofacetRenderRmse"],
                    },
                )
                for r in m["Rows"]
            ],
            best_metric_name=m["BestMetricName"],
            best_roughness=m["BestRoughness"],
            best_metric_value=m["BestMetricValue"],
            principal_planes=[
                PrincipalPlaneSweep(
                    incident_elevation_deg=sweep["IncidentElevationDeg"],
                    samples=[
                        PrincipalPlaneSample(
                            angle_deg=s["AngleDeg"],
                            merl=s["MerlLuminance"],
                            shader_mirror=s["ShaderMirrorLuminance"],
                            physically_exact=s["PhysicallyExactLuminance"],
                        )
                        for s in sweep["Samples"]
                    ],
                )
                for sweep in (m["PrincipalPlanes"] or [])
            ],
        )
        for m in data["Materials"]
    ]
    return data["GeneratedAtUtc"], data["RoughnessSweep"], materials


def plot_material(material: Material, out_svg: Path) -> None:
    roughness = [row.roughness for row in material.rows]

    if material.has_ior:
        fig, (ax_low, ax_dev) = plt.subplots(2, 1, figsize=(6.4, 6.4), sharex=True)

        low = [row.metrics["LowRmse"] for row in material.rows]
        ax_low.plot(roughness, low, marker="o", color="#1f77b4")
        ax_low.set_ylabel("Löw et al. weighted log-error")
        ax_low.set_title(f"{material.name}: model vs. MERL measurement")
        ax_low.grid(True, alpha=0.3)
        if material.best_metric_name == "LowRmse" and material.best_roughness is not None:
            ax_low.axvline(material.best_roughness, color="#d62728", linestyle="--", linewidth=1)
            ax_low.annotate(
                f"best roughness = {material.best_roughness:.2f}",
                xy=(material.best_roughness, material.best_metric_value),
                xytext=(6, 6),
                textcoords="offset points",
                fontsize=8,
                color="#d62728",
            )
    else:
        fig, ax_dev = plt.subplots(1, 1, figsize=(6.4, 4.0))
        ax_dev.set_title(f"{material.name}: model vs. MERL measurement")

    colors = ["#1f77b4", "#ff7f0e", "#2ca02c", "#9467bd"]
    for (key, label), color in zip(DEVIATION_METRICS, colors):
        values = [row.metrics.get(key) for row in material.rows]
        if all(v is None for v in values):
            continue
        xs = [r for r, v in zip(roughness, values) if v is not None]
        ys = [v for v in values if v is not None]
        ax_dev.plot(xs, ys, marker="o", label=label, color=color)

    ax_dev.set_yscale("log")
    ax_dev.set_xlabel("roughness")
    ax_dev.set_ylabel("RMSE (log scale)")
    ax_dev.grid(True, which="both", alpha=0.3)
    ax_dev.legend(fontsize=8, loc="best")
    if (
        not material.has_ior
        and material.best_metric_name == "RgbBaseColorShaderRmse"
        and material.best_roughness is not None
    ):
        ax_dev.axvline(material.best_roughness, color="#d62728", linestyle="--", linewidth=1)

    fig.tight_layout()
    out_svg.parent.mkdir(parents=True, exist_ok=True)
    fig.savefig(out_svg, format="svg")
    plt.close(fig)


def plot_directional(material: Material, out_svg: Path) -> None:
    """Principal-plane deviation plot (Ngan et al. 2005 style): one subplot per swept
    incident elevation, view elevation on the x-axis (signed -- negative is the
    backscatter/retroreflection half, positive is the specular/mirror half, see
    PrincipalPlaneSweep's C# doc comment for the exact convention), raw BRDF luminance
    (log scale) on the y-axis. Requires material.principal_planes to be non-empty --
    callers must check that themselves (materials with no best-fit roughness have none)."""
    sweeps = material.principal_planes
    fig, axes = plt.subplots(1, len(sweeps), figsize=(4.2 * len(sweeps), 4.2), sharey=True)
    if len(sweeps) == 1:
        axes = [axes]

    for ax, sweep in zip(axes, sweeps):
        angles = [s.angle_deg for s in sweep.samples]
        merl = [s.merl for s in sweep.samples]
        shader = [s.shader_mirror for s in sweep.samples]
        ax.plot(angles, merl, color="#000000", linewidth=1.5, label="MERL (measured)")
        ax.plot(
            angles,
            shader,
            color="#ff7f0e",
            linewidth=1.2,
            linestyle="--",
            label="shader-mirror model",
        )
        if all(s.physically_exact is not None for s in sweep.samples):
            exact = [s.physically_exact for s in sweep.samples]
            ax.plot(
                angles,
                exact,
                color="#2ca02c",
                linewidth=1.2,
                linestyle="-.",
                label="physically-exact model",
            )

        theta_i = sweep.incident_elevation_deg
        ax.axvline(theta_i, color="#d62728", linestyle=":", linewidth=1, alpha=0.7)
        ax.axvline(-theta_i, color="#7f7f7f", linestyle=":", linewidth=1, alpha=0.7)
        ax.set_yscale("log")
        ax.set_xlabel("view elevation (deg, signed -- see caption)")
        ax.set_title(f"θi = {theta_i:.0f}°")
        ax.grid(True, which="both", alpha=0.3)

    axes[0].set_ylabel("BRDF luminance (log scale)")
    axes[-1].legend(fontsize=8, loc="best")
    fig.suptitle(
        f"{material.name}: principal-plane deviation @ roughness = {material.best_roughness:.2f}"
    )
    fig.tight_layout()
    out_svg.parent.mkdir(parents=True, exist_ok=True)
    fig.savefig(out_svg, format="svg")
    plt.close(fig)


def format_cell(value: float | None) -> str:
    return "—" if value is None else f"{value:.4f}"


def material_markdown(material: Material, generated_at_utc: str) -> str:
    lines = [
        f"# {material.name}",
        "",
        f"MERL BRDF database file: `{material.merl_file_name}`. IOR data: "
        + ("yes (real n(λ)+ik(λ)) " if material.has_ior else "no (RGB-upsampled base color only) ")
        + f"— see [BRDF Bench overview](index.md) for methodology.",
        "",
        "## Roughness sweep",
        "",
        f"![{material.name} deviation plot](../../images/brdf-bench/{material.slug}.svg)",
        "",
    ]

    if material.best_roughness is not None:
        lines += [
            f"Best roughness (min {material.best_metric_name}): "
            f"**{material.best_roughness:.2f}** "
            f"({material.best_metric_name} = {material.best_metric_value:.4f})",
            "",
        ]

    if material.principal_planes:
        lines += [
            "## Directional deviation at best-fit roughness",
            "",
            "Principal-plane sweep (Ngan et al. 2005 style) at the best-fit roughness "
            "above, for a small set of incident elevations. X-axis is the signed view "
            "elevation: negative angles are the backscatter half (angle = "
            "−incident elevation is exact retroreflection, wo = wi); positive angles are "
            "the specular half (angle = +incident elevation, dotted red line, is the "
            "exact mirror-reflection direction). The dotted grey line marks the "
            "retroreflection direction. Y-axis is raw BRDF luminance (log scale, not "
            "cosine- or illuminant-weighted).",
            "",
            f"![{material.name} directional deviation plot]"
            f"(../../images/brdf-bench/{material.slug}-directional.svg)",
            "",
        ]

    lines += [
        "| Roughness | RgbBaseColorShaderRmse | BrdfRmse | LowRmse | IorBaseColorShaderRmse | MicrofacetRenderRmse |",
        "|---|---|---|---|---|---|",
    ]
    for row in material.rows:
        m = row.metrics
        lines.append(
            f"| {row.roughness:.2f} | {format_cell(m['RgbBaseColorShaderRmse'])} | "
            f"{format_cell(m['BrdfRmse'])} | {format_cell(m['LowRmse'])} | "
            f"{format_cell(m['IorBaseColorShaderRmse'])} | {format_cell(m['MicrofacetRenderRmse'])} |"
        )

    lines += ["", f"_Data generated {generated_at_utc}._"]
    return "\n".join(lines) + "\n"


def index_markdown(generated_at_utc: str, materials: list[Material]) -> str:
    lines = [
        "# BRDF Bench",
        "",
        "Quantitative comparison of Chromancer's metallic-roughness material model "
        "(Cook-Torrance GGX + Schlick-Fresnel) against the "
        "[MERL BRDF database](https://www.merl.com/brdf/) (Matusik et al. 2003) for every "
        "clean bulk/alloy metal sample it contains. Generated by `src/BrdfBench` — see "
        "that project for the full metric definitions "
        "(`RgbBaseColorShaderRmse`, `BrdfRmse`, `LowRmse`, `IorBaseColorShaderRmse`, "
        "`MicrofacetRenderRmse`) and the fixed roughness sweep/sample grid used to compute "
        "them. Measurement only — this does not reflect any change to the production "
        "material/shader implementation.",
        "",
        "| Material | IOR data | Best roughness | Best metric |",
        "|---|---|---|---|",
    ]
    for material in materials:
        ior_cell = "yes" if material.has_ior else "no"
        if material.best_roughness is not None:
            roughness_cell = f"{material.best_roughness:.2f}"
            best_cell = (
                f"{material.best_metric_name} = {material.best_metric_value:.4f} "
                f"@ roughness {material.best_roughness:.2f}"
            )
        else:
            roughness_cell = "—"
            best_cell = "—"
        lines.append(
            f"| [{material.name}]({material.slug}.md) | {ior_cell} | "
            f"{roughness_cell} | {best_cell} |"
        )

    lines += ["", f"_Data generated {generated_at_utc}._"]
    return "\n".join(lines) + "\n"


def toc_yaml(materials: list[Material]) -> str:
    lines = ["- name: Overview", "  href: index.md"]
    for material in materials:
        lines += [f"- name: {material.name}", f"  href: {material.slug}.md"]
    return "\n".join(lines) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", required=True, type=Path, help="BrdfBenchReport JSON path")
    parser.add_argument("--docs-dir", required=True, type=Path, help="docs/ directory root")
    args = parser.parse_args()

    generated_at_utc, _roughness_sweep, materials = load_report(args.data)
    if not materials:
        raise SystemExit(f"'{args.data}' contains no materials -- nothing to plot")

    images_dir = args.docs_dir / "images" / "brdf-bench"
    articles_dir = args.docs_dir / "articles" / "brdf-bench"

    # Fully regenerated output: drop stale pages/plots from a previous run (e.g. a material
    # that no longer appears) before writing the current set.
    shutil.rmtree(images_dir, ignore_errors=True)
    shutil.rmtree(articles_dir, ignore_errors=True)
    images_dir.mkdir(parents=True)
    articles_dir.mkdir(parents=True)

    for material in materials:
        plot_material(material, images_dir / f"{material.slug}.svg")
        if material.principal_planes:
            plot_directional(material, images_dir / f"{material.slug}-directional.svg")
        (articles_dir / f"{material.slug}.md").write_text(
            material_markdown(material, generated_at_utc), encoding="utf-8"
        )

    (articles_dir / "index.md").write_text(
        index_markdown(generated_at_utc, materials), encoding="utf-8"
    )
    (articles_dir / "toc.yml").write_text(toc_yaml(materials), encoding="utf-8")

    print(f"Wrote {len(materials)} material page(s)/plot(s) to {articles_dir} / {images_dir}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

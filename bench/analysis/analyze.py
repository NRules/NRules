#!/usr/bin/env python3
"""Compare NRules benchmark runs.

Reads every run folder under a results directory (one folder per run, written by
the NRules.Benchmark runner), builds tables across runs and benchmarks, and
writes CSV files and an HTML report.

A run folder holds:
  run.json            run metadata (timestamp, version, branch, commit, profile)
  <benchmark>.json    BenchmarkDotNet full JSON report of one benchmark class

Each run is compared with a baseline run. The default baseline is the previous
run; --baseline pins one run for all comparisons.

A case is "improved" when its mean time is lower than the baseline mean by more
than --threshold percent, and "degraded" when it is higher by more than that
(default: 10). The limit is a fixed percentage because two runs of the same code
differ by 1 to 2 percent for a typical case and by more for some: the spread of
iterations inside one run says little about the difference between runs.

The script depends only on the results directory, not on the repository.
"""

from __future__ import annotations

import argparse
import base64
import html
import io
import json
import sys
from pathlib import Path

import numpy as np
import pandas as pd

SUPPORTED_SCHEMA = 1
REPORT_DIR_NAME = "_report"

IMPROVED = "improved"
DEGRADED = "degraded"
UNCHANGED = "unchanged"
NEW = "new"

COLOR_IMPROVED = "#c8e6c9"
COLOR_DEGRADED = "#ffcdd2"
MARK = {IMPROVED: "\u25bc", DEGRADED: "\u25b2", UNCHANGED: "", NEW: ""}


# ---------------------------------------------------------------- loading

def load_runs(results_dir: Path) -> tuple[pd.DataFrame, pd.DataFrame, pd.DataFrame]:
    """Returns (runs, cases, measurements) tables for all runs in the directory."""
    run_rows, case_rows, measurement_rows = [], [], []

    for run_file in sorted(results_dir.glob("*/run.json")):
        run_dir = run_file.parent
        if run_dir.name.startswith("_"):
            continue
        meta = json.loads(run_file.read_text(encoding="utf-8"))
        if meta.get("schemaVersion", 0) > SUPPORTED_SCHEMA:
            print(f"warning: {run_dir.name}: schema {meta['schemaVersion']} is newer than "
                  f"supported schema {SUPPORTED_SCHEMA}; skipped", file=sys.stderr)
            continue

        run_id = meta.get("runId") or run_dir.name
        run_rows.append({
            "run": run_id,
            "timestamp": meta.get("timestampUtc"),
            "label": meta.get("label"),
            "profile": meta.get("profile"),
            "version": meta.get("version"),
            "branch": meta.get("branch"),
            "commit": meta.get("commitShort") or (meta.get("commit") or "")[:8],
            "dirty": meta.get("isDirty"),
            "runtime": meta.get("runtime"),
            "os": meta.get("operatingSystem"),
            "cpu": _cpu_text(meta),
            "memory_gb": meta.get("memoryGb"),
            "duration_s": meta.get("durationSeconds"),
            "warnings": " ".join(meta.get("warnings") or []),
        })
        for warning in meta.get("warnings") or []:
            print(f"warning: {run_dir.name}: {warning}", file=sys.stderr)

        files = [r["file"] for r in meta.get("results", [])]
        if not files:
            files = [p.name for p in run_dir.glob("*.json") if p.name != "run.json"]
        for file_name in files:
            report_path = run_dir / file_name
            if not report_path.exists():
                print(f"warning: {run_dir.name}: missing {file_name}", file=sys.stderr)
                continue
            report = json.loads(report_path.read_text(encoding="utf-8"))
            for benchmark in report.get("Benchmarks", []):
                case_row, measurements = _read_case(run_id, benchmark)
                case_rows.append(case_row)
                measurement_rows.extend(measurements)

    runs = pd.DataFrame(run_rows)
    cases = pd.DataFrame(case_rows)
    measurements = pd.DataFrame(measurement_rows)
    if runs.empty:
        return runs, cases, measurements

    runs["timestamp"] = pd.to_datetime(runs["timestamp"], utc=True, errors="coerce")
    runs = runs.sort_values(["timestamp", "run"]).reset_index(drop=True)
    return runs, cases, measurements


def _cpu_text(meta: dict) -> str | None:
    cpu = meta.get("cpu")
    cores = meta.get("physicalCoreCount") or meta.get("logicalCoreCount") or meta.get("processorCount")
    architecture = meta.get("architecture")
    parts = [str(cpu)] if cpu else []
    if cores:
        parts.append(f"{cores} cores")
    if architecture and not cpu:
        parts.append(str(architecture))
    return ", ".join(parts) or None


def _read_case(run_id: str, benchmark: dict) -> tuple[dict, list[dict]]:
    params = benchmark.get("Parameters") or ""
    name = f"{benchmark.get('Type')}.{benchmark.get('Method')}"
    case = f"{name}({params})" if params else name
    stats = benchmark.get("Statistics") or {}
    memory = benchmark.get("Memory") or {}

    row = {
        "run": run_id,
        "benchmark": benchmark.get("Type"),
        "method": benchmark.get("Method"),
        "params": params,
        "case": case,
        "n": stats.get("N"),
        "mean_ns": stats.get("Mean"),
        "median_ns": stats.get("Median"),
        "stddev_ns": stats.get("StandardDeviation"),
        "stderr_ns": stats.get("StandardError"),
        "min_ns": stats.get("Min"),
        "max_ns": stats.get("Max"),
        "q1_ns": stats.get("Q1"),
        "q3_ns": stats.get("Q3"),
        "allocated_bytes": memory.get("BytesAllocatedPerOperation"),
        "gen0": memory.get("Gen0Collections"),
        "gen1": memory.get("Gen1Collections"),
        "gen2": memory.get("Gen2Collections"),
    }

    measurements = []
    for m in benchmark.get("Measurements") or []:
        # "Workload/Result" is the measured time with the benchmark overhead removed.
        if m.get("IterationMode") == "Workload" and m.get("IterationStage") == "Result":
            operations = m.get("Operations") or 0
            if operations > 0:
                measurements.append({
                    "run": run_id,
                    "case": case,
                    "launch": m.get("LaunchIndex"),
                    "iteration": m.get("IterationIndex"),
                    "ns_per_op": m.get("Nanoseconds") / operations,
                })
    return row, measurements


# ------------------------------------------------------------- comparison

def resolve_run(runs: pd.DataFrame, text: str) -> str:
    """Finds a run by id, id prefix or label."""
    for column in ("run", "label"):
        exact = runs[runs[column] == text]
        if len(exact) >= 1:
            return exact.iloc[-1]["run"]
    prefix = runs[runs["run"].str.startswith(text)]
    if len(prefix) == 1:
        return prefix.iloc[0]["run"]
    raise SystemExit(f"error: cannot find a single run for '{text}'")


def compare(runs: pd.DataFrame, cases: pd.DataFrame, baseline: str | None,
            threshold: float, alloc_tolerance: float) -> pd.DataFrame:
    """Returns one row per (run, case) with the comparison against the baseline run."""
    order = list(runs["run"])
    by_run = {run: frame.set_index("case") for run, frame in cases.groupby("run")}
    frames = []

    for index, run in enumerate(order):
        current = by_run.get(run)
        if current is None:
            continue
        base_run = baseline if baseline is not None else (order[index - 1] if index > 0 else None)
        if base_run == run:
            base_run = None
        base = by_run.get(base_run) if base_run is not None else None

        frame = current[["benchmark", "method", "params", "n", "mean_ns", "median_ns",
                         "stddev_ns", "allocated_bytes"]].copy()
        frame.insert(0, "run", run)
        frame["baseline_run"] = base_run
        if base is None:
            for column in ("baseline_mean_ns", "baseline_stddev_ns", "baseline_allocated_bytes"):
                frame[column] = np.nan
        else:
            frame["baseline_mean_ns"] = base["mean_ns"].reindex(frame.index)
            frame["baseline_stddev_ns"] = base["stddev_ns"].reindex(frame.index)
            frame["baseline_allocated_bytes"] = base["allocated_bytes"].reindex(frame.index)
        frames.append(frame.reset_index())

    result = pd.concat(frames, ignore_index=True)
    numeric = ["mean_ns", "median_ns", "stddev_ns", "allocated_bytes",
               "baseline_mean_ns", "baseline_stddev_ns", "baseline_allocated_bytes"]
    result[numeric] = result[numeric].apply(pd.to_numeric, errors="coerce")

    delta = result["mean_ns"] - result["baseline_mean_ns"]
    result["delta_pct"] = 100.0 * delta / result["baseline_mean_ns"]
    result["status"] = _status(result["delta_pct"], threshold)

    alloc_delta = result["allocated_bytes"] - result["baseline_allocated_bytes"]
    result["alloc_delta_bytes"] = alloc_delta
    result["alloc_delta_pct"] = 100.0 * alloc_delta / result["baseline_allocated_bytes"].replace(0, np.nan)
    alloc_signal = alloc_delta.where(
        alloc_delta.abs() > alloc_tolerance / 100.0 * result["baseline_allocated_bytes"].abs(), 0.0)
    # Without both readings there is nothing to compare: the status is "new", not "unchanged".
    result["alloc_status"] = _status(alloc_signal.where(alloc_delta.notna()), 0.0)
    return result


def _status(signal: pd.Series, threshold: float) -> pd.Series:
    status = pd.Series(UNCHANGED, index=signal.index, dtype=object)
    status[signal > threshold] = DEGRADED
    status[signal < -threshold] = IMPROVED
    status[signal.isna()] = NEW
    return status


# ------------------------------------------------------------- formatting

def format_time(ns: float) -> str:
    if ns is None or pd.isna(ns):
        return ""
    for unit, scale in (("s", 1e9), ("ms", 1e6), ("\u00b5s", 1e3)):
        if abs(ns) >= scale:
            return f"{ns / scale:.3g} {unit}"
    return f"{ns:.3g} ns"


def format_bytes(value: float) -> str:
    if value is None or pd.isna(value):
        return ""
    for unit, scale in (("GB", 1024 ** 3), ("MB", 1024 ** 2), ("KB", 1024)):
        if abs(value) >= scale:
            return f"{value / scale:.3g} {unit}"
    return f"{value:.0f} B"


def _signed(value: float, digits: int = 1) -> str:
    if pd.isna(value):
        return ""
    if np.isinf(value):
        return "+\u221e" if value > 0 else "-\u221e"
    return f"{value:+.{digits}f}"


def wide_table(comparison: pd.DataFrame, runs: pd.DataFrame, kind: str) -> tuple[pd.DataFrame, pd.DataFrame]:
    """Returns (text, status) tables with one row per case and one column per run."""
    order = [run for run in runs["run"] if run in set(comparison["run"])]
    cases = sorted(comparison["case"].unique())
    text = pd.DataFrame("", index=cases, columns=order)
    status = pd.DataFrame(UNCHANGED, index=cases, columns=order)

    for row in comparison.itertuples(index=False):
        if kind == "time":
            cell = format_time(row.mean_ns)
            state = row.status
            if not pd.isna(row.delta_pct):
                cell += f"  {_signed(row.delta_pct)}% {MARK[state]}"
        else:
            cell = format_bytes(row.allocated_bytes)
            state = row.alloc_status
            if not pd.isna(row.alloc_delta_bytes) and row.alloc_delta_bytes != 0:
                if pd.isna(row.alloc_delta_pct):
                    # The baseline is 0 B, so there is no percentage: show the change in bytes.
                    sign = "+" if row.alloc_delta_bytes > 0 else "-"
                    cell += f"  {sign}{format_bytes(abs(row.alloc_delta_bytes))} {MARK[state]}"
                else:
                    cell += f"  {_signed(row.alloc_delta_pct, 2)}% {MARK[state]}"
        text.at[row.case, row.run] = cell.strip()
        status.at[row.case, row.run] = state
    return text, status


def style_table(text: pd.DataFrame, status: pd.DataFrame) -> str:
    def colors(_):
        return status.replace({IMPROVED: f"background-color: {COLOR_IMPROVED}",
                               DEGRADED: f"background-color: {COLOR_DEGRADED}",
                               UNCHANGED: "", NEW: ""})

    styler = text.style.apply(colors, axis=None)
    styler = styler.set_table_attributes('class="results"')
    return styler.to_html()


def summary_table(comparison: pd.DataFrame, runs: pd.DataFrame) -> pd.DataFrame:
    rows = []
    for run in runs["run"]:
        frame = comparison[comparison["run"] == run]
        if frame.empty:
            continue
        compared = frame[frame["status"] != NEW]
        ratio = (compared["mean_ns"] / compared["baseline_mean_ns"]).dropna()
        rows.append({
            "run": run,
            "baseline": frame["baseline_run"].iloc[0] or "",
            "cases": len(frame),
            "improved": int((frame["status"] == IMPROVED).sum()),
            "degraded": int((frame["status"] == DEGRADED).sum()),
            "unchanged": int((frame["status"] == UNCHANGED).sum()),
            "new": int((frame["status"] == NEW).sum()),
            "time, geometric mean ratio": f"{np.exp(np.log(ratio).mean()):.3f}" if len(ratio) else "",
            "alloc improved": int((frame["alloc_status"] == IMPROVED).sum()),
            "alloc degraded": int((frame["alloc_status"] == DEGRADED).sum()),
        })
    return pd.DataFrame(rows)


# ---------------------------------------------------------------- charts

def heatmap_png(comparison: pd.DataFrame, runs: pd.DataFrame, threshold: float) -> bytes | None:
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    import seaborn as sns

    compared = comparison[comparison["status"] != NEW]
    if compared.empty:
        return None
    order = [run for run in runs["run"] if run in set(compared["run"])]
    change = compared.pivot(index="case", columns="run", values="delta_pct").reindex(columns=order).sort_index()
    # Cells inside the tolerance band stay white. Outside it the color starts at a clear tint
    # at the threshold and reaches full strength at four times the threshold.
    limit = max(4.0 * threshold, threshold + 1.0)
    excess = ((change.abs() - threshold) / (limit - threshold)).clip(0.0, 1.0)
    strength = (0.35 + 0.65 * excess).where(change.abs() > threshold, 0.0)
    colored = (np.sign(change) * strength).where(change.notna())

    from matplotlib.colors import LinearSegmentedColormap
    colormap = LinearSegmentedColormap.from_list("change", ["#1b7837", "#ffffff", "#b2182b"])

    height = max(3.0, 0.22 * len(change) + 1.5)
    width = max(7.0, 1.6 * len(order) + 6.0)
    figure, axis = plt.subplots(figsize=(width, height))
    annotations = change.apply(lambda column: column.map(lambda v: "" if pd.isna(v) else f"{v:+.1f}"))
    sns.heatmap(colored, ax=axis, cmap=colormap, vmin=-1.0, vmax=1.0, cbar=False,
                linewidths=0.4, linecolor="#dddddd",
                annot=annotations if change.size <= 400 else False, fmt="", annot_kws={"size": 7})
    axis.set_title(f"Time change, % (colored outside \u00b1{threshold:g}%)", fontsize=10)
    axis.set_xlabel("")
    axis.set_ylabel("")
    axis.tick_params(axis="x", rotation=30, labelsize=8)
    axis.tick_params(axis="y", labelsize=7, length=0)

    # Left-align the case names: shift the labels left by the width of the longest one.
    figure.canvas.draw()
    labels = axis.get_yticklabels()
    if labels:
        widest = max(label.get_window_extent().width for label in labels)
        axis.tick_params(axis="y", pad=widest * 72.0 / figure.dpi + 4)
        for label in labels:
            label.set_horizontalalignment("left")
    figure.tight_layout()

    buffer = io.BytesIO()
    figure.savefig(buffer, format="png", dpi=130)
    plt.close(figure)
    return buffer.getvalue()


def trend_charts(cases: pd.DataFrame, runs: pd.DataFrame) -> list[str]:
    """One interactive chart per benchmark class: mean time per run, relative to the first run of each case."""
    import plotly.graph_objects as go

    order = list(runs["run"])
    position = {run: index for index, run in enumerate(order)}
    charts = []
    include_js = "cdn"

    for benchmark, frame in sorted(cases.groupby("benchmark")):
        figure = go.Figure()
        for case, series in sorted(frame.groupby("case")):
            series = series.dropna(subset=["mean_ns"]).copy()
            if series.empty:
                continue
            series["position"] = series["run"].map(position)
            series = series.sort_values("position")
            reference = series["mean_ns"].iloc[0]
            figure.add_trace(go.Scatter(
                x=series["run"],
                y=series["mean_ns"] / reference,
                error_y=dict(type="data", array=series["stddev_ns"] / reference, thickness=1, width=2),
                mode="lines+markers",
                name=case.split(".", 1)[-1],
                customdata=np.stack([series["mean_ns"].map(format_time),
                                     series["stddev_ns"].map(format_time),
                                     series["allocated_bytes"].map(format_bytes)], axis=-1),
                hovertemplate="%{x}<br>mean %{customdata[0]} \u00b1 %{customdata[1]}"
                              "<br>allocated %{customdata[2]}<br>ratio %{y:.3f}",
            ))
        figure.update_layout(
            title=f"{benchmark}: mean time relative to the first run of each case",
            xaxis=dict(type="category", categoryorder="array", categoryarray=order, title=""),
            yaxis=dict(title="ratio to first run"),
            height=460, margin=dict(l=60, r=20, t=60, b=80), template="plotly_white",
            legend=dict(font=dict(size=10)),
        )
        figure.add_hline(y=1.0, line_dash="dot", line_color="gray")
        charts.append(figure.to_html(full_html=False, include_plotlyjs=include_js))
        include_js = False
    return charts


# ---------------------------------------------------------------- report

CSS = """
body { font-family: -apple-system, 'Segoe UI', Helvetica, Arial, sans-serif; margin: 24px; color: #222; }
h1 { font-size: 22px; } h2 { font-size: 17px; margin-top: 32px; }
table { border-collapse: collapse; font-size: 12px; }
th, td { border: 1px solid #ddd; padding: 3px 8px; text-align: right; white-space: nowrap; }
th { background: #f5f5f5; position: sticky; top: 0; }
table.results th.row_heading, table.plain td:first-child { text-align: left; }
.legend span { padding: 2px 8px; margin-right: 8px; border: 1px solid #ddd; }
.note { color: #555; font-size: 12px; max-width: 900px; }
img { max-width: 100%; }
"""


def write_report(output: Path, runs: pd.DataFrame, cases: pd.DataFrame, comparison: pd.DataFrame,
                 threshold: float, baseline: str | None) -> None:
    parts = ["<!DOCTYPE html><html><head><meta charset='utf-8'><title>NRules benchmark comparison</title>",
             f"<style>{CSS}</style></head><body>", "<h1>NRules benchmark comparison</h1>"]

    baseline_text = f"run {html.escape(baseline)}" if baseline else "the previous run"
    parts.append(
        "<p class='note'>Each run is compared with " + baseline_text + ". "
        f"A case is flagged when its mean time changed by more than {threshold:g}%. "
        "Quick-profile runs have low precision: confirm a flagged change with a second run "
        "before you act on it.</p>"
        f"<p class='legend'><span style='background:{COLOR_IMPROVED}'>{MARK[IMPROVED]} improved (faster, or less memory)</span>"
        f"<span style='background:{COLOR_DEGRADED}'>{MARK[DEGRADED]} degraded (slower, or more memory)</span></p>")

    parts.append("<h2>Runs</h2>")
    run_table = runs.copy()
    run_table["timestamp"] = run_table["timestamp"].dt.strftime("%Y-%m-%d %H:%M:%S UTC")
    parts.append(run_table.fillna("").to_html(index=False, classes="plain", border=0))

    parts.append("<h2>Summary</h2>")
    parts.append(summary_table(comparison, runs).to_html(index=False, classes="plain", border=0))

    image = heatmap_png(comparison, runs, threshold)
    if image is not None:
        (output / "change_heatmap.png").write_bytes(image)
        parts.append("<h2>Time change, all cases</h2>")
        parts.append(f"<img alt='Heatmap of the time change per case and run' src='data:image/png;base64,"
                     f"{base64.b64encode(image).decode('ascii')}'>")

    parts.append("<h2>Time per operation (mean, change against baseline)</h2>")
    parts.append(style_table(*wide_table(comparison, runs, "time")))

    parts.append("<h2>Allocated memory per operation</h2>")
    parts.append(style_table(*wide_table(comparison, runs, "alloc")))

    parts.append("<h2>Trends</h2>")
    parts.extend(trend_charts(cases, runs))

    parts.append("</body></html>")
    (output / "report.html").write_text("\n".join(parts), encoding="utf-8")


def print_console_summary(comparison: pd.DataFrame, runs: pd.DataFrame) -> None:
    summary = summary_table(comparison, runs)
    print(summary.to_string(index=False))

    last = runs["run"].iloc[-1]
    flagged = comparison[(comparison["run"] == last) & comparison["status"].isin([IMPROVED, DEGRADED])]
    if flagged.empty:
        return
    print(f"\nFlagged cases in the latest run ({last}):")
    flagged = flagged.reindex(flagged["delta_pct"].abs().sort_values(ascending=False).index)
    for row in flagged.itertuples(index=False):
        print(f"  {row.status:9} {row.case:80} {format_time(row.baseline_mean_ns):>10} -> "
              f"{format_time(row.mean_ns):>10}  {_signed(row.delta_pct)}%")


# ------------------------------------------------------------------ main

def main() -> int:
    default_results = Path(__file__).resolve().parent.parent / "results"
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("results", nargs="?", type=Path, default=default_results,
                        help="directory with one sub-folder per run (default: ../results next to this script)")
    parser.add_argument("-o", "--output", type=Path, default=None,
                        help=f"output directory (default: <results>/{REPORT_DIR_NAME})")
    parser.add_argument("--baseline", default=None,
                        help="run id, id prefix or label to compare every run with (default: the previous run)")
    parser.add_argument("--threshold", type=float, default=10.0,
                        help="flag a time change when the mean changed by more than this percentage (default: 10.0)")
    parser.add_argument("--alloc-tolerance", type=float, default=1.0,
                        help="ignore allocation changes up to this percentage (default: 1.0)")
    parser.add_argument("--profile", default=None, help="use only runs of this profile (quick or full)")
    parser.add_argument("--last", type=int, default=None, help="use only the last N runs")
    args = parser.parse_args()

    if not args.results.is_dir():
        raise SystemExit(f"error: results directory does not exist: {args.results}")

    runs, cases, measurements = load_runs(args.results)
    if runs.empty or cases.empty:
        raise SystemExit(f"error: no runs found in {args.results}")

    baseline = resolve_run(runs, args.baseline) if args.baseline else None
    if args.profile:
        runs = runs[runs["profile"] == args.profile]
    if args.last:
        keep = runs.tail(args.last)
        if baseline is not None and baseline not in set(keep["run"]):
            keep = pd.concat([runs[runs["run"] == baseline], keep])
        runs = keep
    runs = runs.reset_index(drop=True)
    if runs.empty:
        raise SystemExit("error: no runs left after filtering")
    if baseline is not None and baseline not in set(runs["run"]):
        raise SystemExit(f"error: baseline run {baseline} was removed by the filters")
    if runs["profile"].nunique() > 1:
        print("warning: runs of different profiles are compared; use --profile to separate them", file=sys.stderr)

    cases = cases[cases["run"].isin(runs["run"])].reset_index(drop=True)
    if not measurements.empty:
        measurements = measurements[measurements["run"].isin(runs["run"])].reset_index(drop=True)
    comparison = compare(runs, cases, baseline, args.threshold, args.alloc_tolerance)

    output = args.output or (args.results / REPORT_DIR_NAME)
    output.mkdir(parents=True, exist_ok=True)
    runs.to_csv(output / "runs.csv", index=False)
    cases.to_csv(output / "cases.csv", index=False)
    measurements.to_csv(output / "measurements.csv", index=False)
    comparison.to_csv(output / "comparison.csv", index=False)
    write_report(output, runs, cases, comparison, args.threshold, baseline)

    print_console_summary(comparison, runs)
    print(f"\nReport: {output / 'report.html'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

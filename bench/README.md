# NRules benchmarks

- `NRules.Benchmark/` — BenchmarkDotNet benchmarks and the runner.
- `analysis/` — Python script that compares runs.
- `results/` — one folder per run. Not tracked in git.

## Run benchmarks

```bash
dotnet build -c Release bench/NRules.Benchmark/NRules.Benchmark

# All benchmarks, quick profile
dotnet bench/NRules.Benchmark/NRules.Benchmark/bin/Release/net10.0/NRules.Benchmark.dll --filter '*'

# Rule-level benchmarks only, with a label
dotnet bench/NRules.Benchmark/NRules.Benchmark/bin/Release/net10.0/NRules.Benchmark.dll --anyCategories Meta --label "before join index"

# Some benchmarks, full profile
dotnet bench/NRules.Benchmark/NRules.Benchmark/bin/Release/net10.0/NRules.Benchmark.dll --filter '*TwoFactJoinRule*' --profile full
```

Options of the runner (all other options go to BenchmarkDotNet):

| Option | Meaning |
|---|---|
| `--profile quick` | Default. In-process, 1 launch, 3 warmup iterations, 12 measured iterations of 100 ms. Fast, low precision. |
| `--profile full` | BenchmarkDotNet default job in a separate process per case. Slow, high precision. |
| `--label <text>` | Free text stored in the run metadata. The analysis script accepts it as a run name. |
| `--results <dir>` | Root directory for run folders. Default: `bench/results`. |

Job settings, diagnosers and exporters are defined in one place: `NRules.Benchmark/NRules.Benchmark/Infrastructure/BenchmarkConfig.cs`. Do not put job attributes on benchmark classes.

Commit your changes before a run that you want to keep. A run from a working tree with uncommitted changes is marked `-dirty`, and its commit hash does not identify the code that was measured.

## Result files

Each run writes `results/<UTC timestamp>_<commit>[-dirty]/`:

| File | Content |
|---|---|
| `run.json` | Run metadata: `schemaVersion`, `runId`, `timestampUtc`, `label`, `profile`, `arguments`, `version`, `branch`, `commit`, `commitShort`, `commitTimestamp`, `isDirty`, BenchmarkDotNet version, runtime, OS, machine, duration, and the list of result files. |
| `<benchmark class>.json` | BenchmarkDotNet full JSON report of one benchmark class: for each case the parameters, all measurements, the statistics and the memory figures. |
| `*.log` | BenchmarkDotNet log of the run. |

## Compare runs

```bash
python3 -m venv bench/analysis/.venv
bench/analysis/.venv/bin/pip install -r bench/analysis/requirements.txt

bench/analysis/.venv/bin/python bench/analysis/analyze.py                      # each run against the previous run
bench/analysis/.venv/bin/python bench/analysis/analyze.py --baseline <run>     # each run against one run (id, id prefix or label)
bench/analysis/.venv/bin/python bench/analysis/analyze.py --profile quick --last 5
```

The script reads all run folders and writes to `results/_report/`:

| File | Content |
|---|---|
| `report.html` | Run list, summary per run, heatmap of z, tables of time and allocated memory per case and run, trend charts. |
| `runs.csv`, `cases.csv` | One row per run; one row per run and case with the statistics. |
| `measurements.csv` | One row per measured iteration. |
| `comparison.csv` | One row per run and case with baseline, change in percent, z and status. |
| `z_heatmap.png` | The heatmap as an image. |

Comparison rule: `z = (mean − baseline mean) / sqrt((sd² + baseline sd²) / 2)`.

- Time: a case is flagged as improved when `z < −1` and as degraded when `z > 1` (`--threshold`), and only when the mean changed by at least 5 % (`--min-change`).
- Allocated memory: flagged on a change above 1 % (`--alloc-tolerance`).

The 5 % limit is necessary. The standard deviation inside one quick run is about 0.3 % of the mean, but two runs of the same code differ by 1.3 % in the median case and by 5 % in the worst twentieth. With z alone, 129 of 177 cases were flagged between two runs of identical code; with the 5 % limit, 11 were. Treat a single flagged case as a reason to run again, not as a result.

The script needs only the results directory (first argument), not the repository.

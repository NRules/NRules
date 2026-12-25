# NRules benchmarks

- `NRules.Benchmark/` — BenchmarkDotNet benchmarks and the runner.
- `analysis/` — Python script that compares runs.
- `results/` — one folder per run. Not tracked in git.

## Run benchmarks

Run the commands from the repository root.

```bash
# Build NRules and the benchmarks; the binaries go to build/bin/NRules.Benchmark
./build.sh Build Benchmark

# All benchmarks, quick profile
dotnet build/bin/NRules.Benchmark/net10.0/NRules.Benchmark.dll --filter '*'

# Rule-level benchmarks only, with a label
dotnet build/bin/NRules.Benchmark/net10.0/NRules.Benchmark.dll --anyCategories Meta --label "before join index"

# Some benchmarks, full profile
dotnet build/bin/NRules.Benchmark/net10.0/NRules.Benchmark.dll --filter '*TwoFactJoinRule*' --profile full
```

Options of the runner (all other options go to BenchmarkDotNet):

| Option | Meaning |
|---|---|
| `--profile quick` | Default. In-process, 1 launch, 3 warmup iterations, 9 measured iterations of 100 ms. Fast, low precision. |
| `--profile full` | BenchmarkDotNet default job in a separate process per case. Slow, high precision. |
| `--label <text>` | Free text stored in the run metadata. The analysis script accepts it as a run name. |
| `--results <dir>` | Root directory for run folders. Default: `bench/results`. |

Job settings, diagnosers and exporters are defined in one place: `NRules.Benchmark/NRules.Benchmark/Infrastructure/BenchmarkConfig.cs`. Do not put job attributes on benchmark classes.

Commit your changes and rebuild before a run that you want to keep. The run records the commit that the NRules assembly was built from, not the commit that is checked out. If the two differ, or NRules and the benchmarks were built from different commits, the runner prints a warning and stores it in `run.json`; the report shows it in the run list. A run from a working tree with uncommitted changes or untracked files is marked `-dirty`, and its commit hash does not identify the code that was measured.

## Result files

Each run writes `results/<UTC timestamp>_<commit>[-dirty]/`:

| File | Content |
|---|---|
| `run.json` | Run metadata: `schemaVersion`, `runId`, `timestampUtc`, `label`, `profile`, `arguments`, `version`, `branch`, `commit`, `commitShort`, `commitTimestamp` (the commit NRules was built from), `engineBuildCommit`, `runnerBuildCommit`, `checkoutCommit`, `isDirty`, `warnings`, BenchmarkDotNet version, runtime, OS name and version, architecture, CPU model and core counts, memory, duration, and the list of result files. |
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
| `report.html` | Run list, summary per run, heatmap of the time change, tables of time and allocated memory per case and run, trend charts. |
| `runs.csv`, `cases.csv` | One row per run; one row per run and case with the statistics. |
| `measurements.csv` | One row per measured iteration. |
| `comparison.csv` | One row per run and case with baseline, change in percent and status. |
| `change_heatmap.png` | The heatmap as an image. |

Comparison rule:

- Time: a case is flagged as improved or degraded when its mean changed by more than 10 % against the baseline (`--threshold`).
- Allocated memory: flagged on a change above 1 % (`--alloc-tolerance`).

The limit is a fixed percentage because of run-to-run noise. Two quick runs of the same code differ by 1 to 2 % for a typical case, by more than 5 % for about one case in ten, and by up to 14 % in the worst case seen. The 10 % band is above most of that noise, so it also hides real changes smaller than 10 %; use `--threshold` to look closer.

The script needs only the results directory (first argument), not the repository.

param (
    [string]$target = 'Build',
    [string]$component = 'Core'
)

$version = '1.0.6'
$configuration = 'Release'

if (Test-Path Env:CI) { $version = $Env:APPVEYOR_BUILD_VERSION }
if (Test-Path Env:CI) { $configuration = $Env:CONFIGURATION }

$components = @{
    'NRules' = @{
        name = 'NRules'
        solution_file = 'src\NRules\NRules.sln'
        package = @{
            bin = @{
                artifacts = @('netstandard2.0', 'netstandard2.1')
                'netstandard2.0' = @{
                    include = @(
                        "NRules\bin\$configuration\netstandard2.0",
                        "NRules.Fluent\bin\$configuration\netstandard2.0",
                        "NRules.RuleModel\bin\$configuration\netstandard2.0",
                        "NRules.Json\bin\$configuration\netstandard2.0",
                        "NRules.Testing\bin\$configuration\netstandard2.0"
                    )
                }
                'netstandard2.1' = @{
                    include = @(
                        "NRules\bin\$configuration\netstandard2.1",
                        "NRules.Fluent\bin\$configuration\netstandard2.1",
                        "NRules.RuleModel\bin\$configuration\netstandard2.1",
                        "NRules.Json\bin\$configuration\netstandard2.1",
                        "NRules.Testing\bin\$configuration\netstandard2.1"
                    )
                }
            }
            nuget = @(
                'NRules.RuleModel',
                'NRules.Fluent',
                'NRules.Runtime',
                'NRules',
                'NRules.Json',
                'NRules.Testing'
            )
        }
    };
    'NRules.Debugger.Visualizer' = @{
        name = 'NRules.Debugger.Visualizer'
        os = @('windows')
        solution_file = 'src\NRules.Debugger.Visualizer\NRules.Debugger.Visualizer.sln'
        package = @{
            bin = @{
                artifacts = @('debugger-side', 'debuggee-side-netstandard2.0')
                'debugger-side' = @{
                    include = @(
                        "NRules.Debugger.Visualizer\bin\$configuration\net472\NRules.Debugger.Visualizer.dll"
                    )
                    output = "."
                }
                'debuggee-side-netstandard2.0' = @{
                    include = @(
                        "NRules.Debugger.Visualizer.DebuggeeSide\bin\$configuration\netstandard2.0\NRules.Debugger.Visualizer.DebuggeeSide.dll"
                    )
                    output = "netstandard2.0"
                }
            }
        }
    };
    'NRules.Integration.Autofac' = @{
        name = 'NRules.Integration.Autofac'
        solution_file = 'src\NRules.Integration\NRules.Integration.Autofac\NRules.Integration.Autofac.sln'
        package = @{
            bin = @{
                artifacts = @('netstandard2.0', 'netstandard2.1')
                'netstandard2.0' = @{
                    include = @(
                        "NRules.Integration.Autofac\bin\$configuration\netstandard2.0"
                    )
                }
                'netstandard2.1' = @{
                    include = @(
                        "NRules.Integration.Autofac\bin\$configuration\netstandard2.1"
                    )
                }
            }
            nuget = @(
                'NRules.Integration.Autofac'
            )
        }
    };
    'NRules.Integration.SimpleInjector' = @{
        name = 'NRules.Integration.SimpleInjector'
        solution_file = 'src\NRules.Integration\NRules.Integration.SimpleInjector\NRules.Integration.SimpleInjector.sln'
        package = @{
            bin = @{
                artifacts = @('netstandard2.0', 'netstandard2.1')
                'netstandard2.0' = @{
                    include = @(
                        "NRules.Integration.SimpleInjector\bin\$configuration\netstandard2.0"
                    )
                }
                'netstandard2.1' = @{
                    include = @(
                        "NRules.Integration.SimpleInjector\bin\$configuration\netstandard2.1"
                    )
                }
            }
            nuget = @(
                'NRules.Integration.SimpleInjector'
            )
        }
    };
    'NRules.Integration.DependencyInjection' = @{
        name = 'NRules.Integration.DependencyInjection'
        solution_file = 'src\NRules.Integration\NRules.Integration.DependencyInjection\NRules.Integration.DependencyInjection.sln'
        package = @{
            bin = @{
                artifacts = @('netstandard2.0', 'netstandard2.1')
                'netstandard2.0' = @{
                    include = @(
                        "NRules.Integration.DependencyInjection\bin\$configuration\netstandard2.0"
                    )
                }
                'netstandard2.1' = @{
                    include = @(
                        "NRules.Integration.DependencyInjection\bin\$configuration\netstandard2.1"
                    )
                }
            }
            nuget = @(
                'NRules.Integration.DependencyInjection'
            )
        }
    };
    'Samples.GettingStarted' = @{
        name = 'GettingStarted'
        solution_file = 'samples\GettingStarted\GettingStarted.sln'
    };
    'Samples.SimpleRules' = @{
        name = 'SimpleRules'
        solution_file = 'samples\SimpleRules\SimpleRules.sln'
    };
    'Samples.RuleBuilder' = @{
        name = 'RuleBuilder'
        solution_file = 'samples\RuleBuilder\RuleBuilder.sln'
    };
    'Samples.JsonRules' = @{
        name = 'JsonRules'
        solution_file = 'samples\JsonRules\JsonRules.sln'
    };
    'Samples.DependencyInjection' = @{
        name = 'DependencyInjection'
        solution_file = 'samples\DependencyInjection\DependencyInjection.sln'
    };
    'Benchmark' = @{
        name = 'NRules.Benchmark'
        solution_file = 'bench\NRules.Benchmark\NRules.Benchmark.sln'
        package = @{
            bin = @{
                artifacts = @('net10.0')
                'net10.0' = @{
                    include = @(
                        "NRules.Benchmark\bin\$configuration\net10.0"
                    )
                }
            }
        }
        bench = @{
            frameworks = @('net10.0')
            runner = 'NRules.Benchmark'
            categories = @('Micro')
        }
    };
    'Documentation' = @{
        name = 'Documentation'
        doc = @{
            docfx = @{
                project_file = 'docs\docfx.json'
            }
        }
        output = @('build\docs')
    };
}

$core = @('NRules')
$visualizer = @('NRules.Debugger.Visualizer')
$integration = $components.keys | Where-Object { $_.StartsWith("NRules.Integration") }
$samples = $components.keys | Where-Object { $_.StartsWith("Samples.") }
$benchmark = @('Benchmark')
$documenation = @('Documentation')

$componentList = @()
if ($component -eq "Core") {
    $componentList += $core
} elseif ($component -eq "Visualizer") {
    $componentList += $visualizer
} elseif ($component -eq "Integration") {
    $componentList += $integration
} elseif ($component -eq "Samples") {
    $componentList += $samples
} elseif ($component -eq "All") {
    $componentList += $core
    $componentList += $visualizer
    $componentList += $integration
    $componentList += $samples
    $componentList += $benchmark
    $componentList += $documenation
} else {
    $componentList += $component
}

$psakeVersion = '5.0.4'
$moduleDir = Join-Path $PSScriptRoot 'build/modules'
$psakeManifest = Join-Path $moduleDir "psake/$psakeVersion/psake.psd1"
if (-not (Test-Path $psakeManifest)) {
    New-Item -ItemType Directory -Path $moduleDir -Force -ErrorAction Stop | Out-Null
    Save-Module -Name psake -RequiredVersion $psakeVersion -Repository PSGallery -Path $moduleDir -ErrorAction Stop
}
Import-Module $psakeManifest -ErrorAction Stop

. (Join-Path $PSScriptRoot 'tools/build/buildutils.ps1')

$baseDir = Resolve-Path .
$componentList | ForEach-Object {
    $comp = $components[$_]
    if (-not (IsCompatibleOs $comp.os)) {
        Write-Host "Skipping $($comp.name): not supported on $(GetOsName)" -ForegroundColor Yellow
        return
    }
    Invoke-psake .\tools\build\psakefile.ps1 $target -properties @{version=$version;configuration=$configuration;baseDir=$baseDir} -parameters @{component=$comp}
    if (-not $psake.build_success) {
        break
    }
}

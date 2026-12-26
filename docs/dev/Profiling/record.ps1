# Records hardware-counter samples of the headless benchmark, one trace per case.
# Run from an elevated PowerShell (kernel tracing needs admin):
#   powershell -ExecutionPolicy Bypass -File M:\Unity\Projects\uvjson\docs\dev\Profiling\record.ps1 -OutDir <folder>
# -NoTrace runs the same benchmark cases without tracing (no admin needed), to check the setup.
#
# Recorders, tried in this order with a 2-second test trace; the first that writes a file records the cases:
#   wpr-toolkit   the Windows Performance Toolkit's wpr with uvjson-pmc.wprp
#   wpr-system    System32's wpr with uvjson-pmc.wprp (10.0.19041 here: its -stop failed with 0x80070006)
#   xperf         xperf -pmcprofile with the same counters and intervals
#   xperf-default xperf -pmcprofile at the default interval (65536), in case per-counter intervals are refused
# Everything the tools print goes to trace.log in the output folder.
param(
	[Parameter(Mandatory = $true)][string]$OutDir,
	[string]$Unity = "C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe",
	[string]$Project = "M:\Unity\Projects\uvjson\uvjson",
	[string[]]$Only = @(),
	[string]$Recorder = "",
	[switch]$NoTrace
)

# Continue, not Stop: Windows PowerShell 5.1 turns any native stderr line into a terminating error under Stop.
# Failures are checked explicitly below.
$ErrorActionPreference = "Continue"

$cases = @(
	@{ Name = "stage1-monkey";      Variant = "Stage1RefillUtf8";   Input = "monkey" },
	@{ Name = "structural-monkey";  Variant = "TwoStageIndexUtf8";  Input = "monkey" },
	@{ Name = "structural-strings"; Variant = "TwoStageIndexUtf8";  Input = "strings" },
	@{ Name = "schema-monkey";      Variant = "TwoStageSchemaUtf8"; Input = "monkey" }
)

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
	[Security.Principal.WindowsBuiltInRole]::Administrator)

if ($NoTrace -eq $false -and $admin -eq $false) { throw "Run this from an elevated PowerShell (or pass -NoTrace)." }
if (Get-Process -Name Unity -ErrorAction SilentlyContinue) { throw "Another Unity.exe is running; it would skew the samples." }
if (Test-Path (Join-Path $Project "Temp\UnityLockfile")) { throw "The project is open in the Editor; close it first." }

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# The long form of the path (no 8.3 "~1" parts)
$OutDir = (Get-Item -LiteralPath $OutDir).FullName
$traceLog = Join-Path $OutDir "trace.log"

$toolkit = "C:\Program Files (x86)\Windows Kits\10\Windows Performance Toolkit"
$wprToolkit = Join-Path $toolkit "wpr.exe"
$wprSystem = Join-Path $env:WINDIR "System32\wpr.exe"
$xperf = Join-Path $toolkit "xperf.exe"
$profile = (Join-Path $PSScriptRoot "uvjson-pmc.wprp") + "!uvjson"

$counters = "UnhaltedCoreCycles,InstructionRetired,BranchMispredictsRetired,LLCMisses"
$intervals = "-setprofint 100003 UnhaltedCoreCycles -setprofint 100003 InstructionRetired " +
	"-setprofint 4099 BranchMispredictsRetired -setprofint 4099 LLCMisses"
$xperfKernel = Join-Path $OutDir "kernel.etl"
$xperfStart = "-on PROC_THREAD+LOADER+PMC_PROFILE -pmcprofile $counters -f `"$xperfKernel`" " +
	"-buffersize 1024 -minbuffers 256 -maxbuffers 1024"

# Runs a tool with its output appended to trace.log, returns its exit code
function Invoke-Logged([string]$tool, [string]$arguments)
{
	Add-Content -Path $traceLog -Value "$(Get-Date -Format HH:mm:ss) $(Split-Path $tool -Leaf) $arguments"
	$out = Join-Path $OutDir "tool.out"
	$err = Join-Path $OutDir "tool.err"
	$process = Start-Process -FilePath $tool -ArgumentList $arguments -NoNewWindow -Wait -PassThru `
		-RedirectStandardOutput $out -RedirectStandardError $err
	$code = $process.ExitCode
	Get-Content -LiteralPath $out, $err -ErrorAction SilentlyContinue | Where-Object { $_.Trim() -ne "" } |
		ForEach-Object { Add-Content -Path $traceLog -Value "  $_" }
	Remove-Item -LiteralPath $out, $err -ErrorAction SilentlyContinue
	Add-Content -Path $traceLog -Value "  exit $code"
	return $code
}

function Clear-Sessions([string]$recorder)
{
	if ($recorder -like "xperf*") { Invoke-Logged $xperf "-stop" | Out-Null }
	else { Invoke-Logged $wprToolkit "-cancel" | Out-Null }
}

function Start-Trace([string]$recorder)
{
	switch ($recorder)
	{
		"wpr-toolkit" { return Invoke-Logged $wprToolkit "-start `"$profile`" -filemode" }
		"wpr-system" { return Invoke-Logged $wprSystem "-start `"$profile`" -filemode" }
		"xperf" { return Invoke-Logged $xperf "$xperfStart $intervals" }
		"xperf-default" { return Invoke-Logged $xperf $xperfStart }
	}
}

function Stop-Trace([string]$recorder, [string]$etl)
{
	switch ($recorder)
	{
		"wpr-toolkit" { return Invoke-Logged $wprToolkit "-stop `"$etl`"" }
		"wpr-system" { return Invoke-Logged $wprSystem "-stop `"$etl`"" }
		default
		{
			# -d stops the kernel logger and merges it with the image rundown into one file
			$code = Invoke-Logged $xperf "-d `"$etl`""
			Remove-Item -LiteralPath $xperfKernel -ErrorAction SilentlyContinue
			return $code
		}
	}
}

function Test-Recorder([string]$recorder)
{
	Clear-Sessions $recorder
	$etl = Join-Path $OutDir "test-$recorder.etl"
	Remove-Item -LiteralPath $etl -ErrorAction SilentlyContinue

	if ((Start-Trace $recorder) -ne 0) { Clear-Sessions $recorder; return $false }

	Start-Sleep -Seconds 2
	Stop-Trace $recorder $etl | Out-Null
	$ok = (Test-Path -LiteralPath $etl) -and (Get-Item -LiteralPath $etl).Length -gt 0
	Remove-Item -LiteralPath $etl -ErrorAction SilentlyContinue
	Clear-Sessions $recorder
	return $ok
}

if ($NoTrace -eq $false)
{
	$candidates = if ($Recorder -ne "") { @($Recorder) } else { @("wpr-toolkit", "wpr-system", "xperf", "xperf-default") }
	$Recorder = ""

	foreach ($candidate in $candidates)
	{
		Write-Host "$(Get-Date -Format HH:mm:ss) testing $candidate"

		if (Test-Recorder $candidate)
		{
			$Recorder = $candidate
			break
		}
	}

	if ($Recorder -eq "") { throw "No recorder wrote a trace; see $traceLog." }
	Write-Host "$(Get-Date -Format HH:mm:ss) recording with $Recorder"
	Set-Content -Path (Join-Path $OutDir "recorder.txt") -Value $Recorder
}

foreach ($case in $cases)
{
	if ($Only.Count -gt 0 -and $Only -notcontains $case.Name) { continue }

	$name = $case.Name
	Write-Host "$(Get-Date -Format HH:mm:ss) $name"

	$env:UVJSON_BENCHMARK = "1"
	$env:UVJSON_BENCHMARK_VARIANTS = $case.Variant
	$env:UVJSON_BENCHMARK_INPUTS = $case.Input
	$env:UVJSON_BENCHMARK_OUT = Join-Path $OutDir "$name.md"

	$arguments = "-batchmode -projectPath `"$Project`" -runTests -testPlatform EditMode " +
		"-testFilter `"ValidatorBenchmarks\.Throughput`" -testResults `"$OutDir\$name.xml`" " +
		"-logFile `"$OutDir\$name.log`" --burst-force-sync-compilation"

	if ($NoTrace -eq $false)
	{
		Clear-Sessions $Recorder
		$code = Start-Trace $Recorder
		if ($code -ne 0) { throw "Starting the trace failed ($code); see $traceLog." }
	}

	try
	{
		$process = Start-Process -FilePath $Unity -ArgumentList $arguments -PassThru -Wait
		Write-Host "  Unity exited with $($process.ExitCode), pid $($process.Id)"
		Set-Content -Path (Join-Path $OutDir "$name.pid") -Value $process.Id
	}
	finally
	{
		if ($NoTrace -eq $false)
		{
			$etl = Join-Path $OutDir "$name.etl"
			$code = Stop-Trace $Recorder $etl
			if ((Test-Path -LiteralPath $etl) -eq $false) { Write-Host "  no trace written ($code); see $traceLog" }
		}
	}
}

Write-Host "$(Get-Date -Format HH:mm:ss) done: $OutDir"

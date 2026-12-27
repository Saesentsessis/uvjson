# Device check for the ARM paths

Runs uvjson's public `JsonValidator` API on a phone over cases generated in the Editor, and compares code, position,
metadata and token length with the x64 (AVX2) results computed there. It also compiles about 4,000 random schemas, a third of
them damaged, and compares every byte of the result, or the error message. `BatchCheck` validates the same cases in batches on all worker threads, and times
batches of strings. `BakedCheck` uses schemas made from C# types, which the build puts
into the player. Not part of the package: it goes into a scratch copy of the
dev project.

1. Copy `uvjson/Assets`, `Packages` and `ProjectSettings` to a scratch folder (outside the repository). Put
   `NeonCheck.cs`, `BakedCheck.cs`, `BatchCheck.cs`, `ScheduleCheck.cs` and `NeonCheck.asmdef` in its `Assets/NeonCheck/`, and the `Editor/` folder in `Assets/NeonCheck/Editor/`.
2. Generate the cases (Windows target, Burst AVX2):
   `Unity.exe -batchmode -quit -nographics -projectPath <copy> -executeMethod NeonCheckBuild.Generate --burst-force-sync-compilation`
   (writes `Assets/Resources/neon_cases.bytes`). `-executeMethod NeonCheckBuild.CheckInEditor --burst-disable-compilation` then
   checks the code without vectors against them.
3. Run `docs/dev/Scripts/burst_dump.sh` for `ARMV8A_AARCH64` and check that it ends with "0 methods with aborts": Burst can drop
   code on one target without an error, and the app then dies in its first case. Build: `-buildTarget Android -executeMethod NeonCheckBuild.BuildArm64` (or `BuildArmv7`); the APK lands in `<copy>/Builds/`.
   The build reports about 29 "errors": the type database's "Assembly index ... was not found" on a fresh copy, not
   compile errors.
4. Run, always through the shared claim on the phone (see "Shared test devices" in `~/.claude/CLAUDE.md`):
   `python ~/.claude/docs/scripts/device.py run 11T 10 "uvjson device check" -- env KEEP=1 bash run_device.sh <serial> <apk> <log>`. The script installs, launches, waits for `NEONCHECK done`, saves the Unity log and
   uninstalls; it stops early if the app throws or isn't running any more. HyperOS asks on the phone before an install over USB; if the prompt times out the install fails
   (`INSTALL_FAILED_USER_RESTRICTED`). After installing once by hand, `SKIP_INSTALL=1` runs without reinstalling.

## Benchmark (2026-12-24)

The same APK times several versions of the package, interleaved in one process, on the phone's fastest and slowest core.
With `Assets/Resources/bench.bytes` present, `NeonBench` runs after the check. Before step 3:

1. Also copy `NeonBench.cs` and `Shared/` to `Assets/NeonCheck/`. Leave the package's `Tests` and `Samples~` out, and keep
   only the `com.unity.modules.*`, Burst and Collections lines of the manifest.
2. `python -I make_inputs.py <copy> [name,name]` writes the inputs, or only those (needs `External/simdjson-data`).
3. `python -I prepare_variants.py <copy> VOld=<Runtime folder of the old version> VNew=<Runtime folder> [VName=<folder>:<patch>]`
   copies each version in as a renamed assembly. Patches switch one feature off or move a threshold.
4. Run with `WAIT_FOR="NEONBENCH done" KEEP=1 run_device.sh ...`; `KEEP=1` leaves the app installed, so the next APK is an update
   and HyperOS doesn't ask again. The result lines are `NEONBENCH row core|input|kind|variant|best MB/s|median MB/s|ns`.
   Inputs without a schema are schemas: kind `compile` times compiling them from text.

`-buildTarget Win64 -executeMethod NeonCheckBuild.BenchInEditor --burst-force-sync-compilation` runs the same comparison on the
desktop. Give it each version twice: the difference between two copies of one version is the noise (about 3%).

Several runs go in one script, with `python ~/.claude/docs/scripts/device.py yield || exit` between them. Don't restart adb: other sessions use it too.
Generating the cases, the ARM check and the builds load the PC: run them inside `device.py share PC <minutes> "<what for>" -- <command>`. Only timings on the desktop
(`BenchInEditor`) go inside `device.py run PC <minutes> "<what for>" -- <command>`, which keeps other sessions' work away meanwhile.

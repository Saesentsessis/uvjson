# Device check for the ARM paths

Runs uvjson's public `JsonValidator` API on a phone over cases generated in the Editor, and compares code, position
and metadata with the x64 (AVX2) results computed there. Not part of the package: it goes into a scratch copy of the
dev project.

1. Copy `uvjson/Assets`, `Packages` and `ProjectSettings` to a scratch folder (outside the repository). Put
   `NeonCheck.cs` and `NeonCheck.asmdef` in its `Assets/NeonCheck/`, and the `Editor/` folder in `Assets/NeonCheck/Editor/`.
2. Generate the cases (Windows target, Burst AVX2):
   `Unity.exe -batchmode -quit -nographics -projectPath <copy> -executeMethod NeonCheckBuild.Generate --burst-force-sync-compilation`
   (writes `Assets/Resources/neon_cases.bytes`).
3. Build: `-buildTarget Android -executeMethod NeonCheckBuild.BuildArm64` (or `BuildArmv7`); the APK lands in `<copy>/Builds/`.
   The build reports about 29 "errors": the type database's "Assembly index ... was not found" on a fresh copy, not
   compile errors.
4. Run: `run_device.sh <serial> <apk> <log>` installs, launches, waits for `NEONCHECK done`, saves the Unity log and
   uninstalls. HyperOS asks on the phone before an install over USB; if the prompt times out the install fails
   (`INSTALL_FAILED_USER_RESTRICTED`). After installing once by hand, `SKIP_INSTALL=1` runs without reinstalling.

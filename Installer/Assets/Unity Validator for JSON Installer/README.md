# Unity Validator for JSON Installer

Editor scripts packed into `Unity-Validator-for-JSON-Installer.unitypackage`. When the package is imported into a
project, `Installer` (`[InitializeOnLoad]`) edits that project's `Packages/manifest.json`:

- adds the OpenUPM scoped registry (`package.openupm.com`) with the `com.saesentsessis` scope;
- adds the dependency `com.saesentsessis.uvjson` at `Installer.Version`, upgrading an older version but never
  downgrading a newer one.

This folder lives in the `Installer` Unity project, **not** in the UPM package (`uvjson/Assets/root`). The
`IVAN_MURZAK_INSTALLER_PROJECT` define (set in this project's Player Settings) keeps the installer from editing this
project's own manifest.

## Version

`Installer.Version` is updated together with `package.json` by `commands/bump-version.ps1`.

## CI export

Release CI calls `Saesentsessis.Json.Schema.Installer.PackageExporter.ExportPackage` via GameCI `unity-builder` to
produce `build/Unity-Validator-for-JSON-Installer.unitypackage`.

## Tests

`Tests/ManifestInstallerTests.cs` runs `AddScopedRegistryIfNeeded` on every manifest in `Tests/Files/` and compares
the result with `Tests/Files/Correct/correct_manifest.json`. `Tests/VersionComparisonTests.cs` covers the
upgrade-only version check.

The tests aren't in the exported package (`Tests/PackageExporterTests.cs`): they don't compile in a project without the Unity
Test Framework, and the installer doesn't run in a project with compile errors.

## Deploy docs

- [Deploy to OpenUPM](../../../docs/Deploy-OpenUPM.md)
- [Deploy using GitHub](../../../docs/Deploy-GitHub.md)
- [Deploy to npmjs.com](../../../docs/Deploy-npmjs.md)
- [OpenUPM signing](../../../docs/openupm-signing.md)

Based on [Ivan Murzak’s Unity-Package-Template](https://github.com/IvanMurzak/Unity-Package-Template). Maintained by
Saesentsessis under MIT.

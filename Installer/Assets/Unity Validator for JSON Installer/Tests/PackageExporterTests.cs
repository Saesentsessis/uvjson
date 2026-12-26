/*
┌────────────────────────────────────────────────────────────────────────────┐
│  Author: Saesentsessis (https://github.com/Saesentsessis)                  │
│  Repository: GitHub (https://github.com/Saesentsessis/Unity-Package-Template) │
│  Copyright (c) 2025–2026 Saesentsessis                                     │
│  Licensed under the MIT License.                                           │
│  See the LICENSE file in the project root for more information.            │
└────────────────────────────────────────────────────────────────────────────┘
*/
using System.Linq;
using NUnit.Framework;

namespace Saesentsessis.Json.Schema.Installer.Tests
{
    public class PackageExporterTests
    {
        const string PackagePath = "Assets/Unity Validator for JSON Installer/";

        [Test]
        public void ExportedPaths_AreTheInstallerWithoutItsTests()
        {
            var expected = new[]
            {
                "Installer.Manifest.cs", "Installer.cs", "PackageExporter.cs", "README.md", "Saesentsessis.Json.Schema.Installer.asmdef", "SimpleJSON.cs"
            };

            CollectionAssert.AreEquivalent(expected.Select(name => PackagePath + name), PackageExporter.GetExportedPaths());
        }
    }
}

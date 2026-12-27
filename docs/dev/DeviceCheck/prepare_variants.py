"""Copies versions of the package's Runtime folder into a scratch project as renamed assemblies, for NeonBench.
Usage: python -I prepare_variants.py <scratch project> Name=<Runtime folder>[:patch,patch] ...
Patches: nodigits, window (no short-number path), lenN (SIMD counting above N units), noflat, flatN
(threshold N), rev (see below)."""
import os, re, shutil, sys

HERE = os.path.dirname(os.path.abspath(__file__))
CORE = "Validation/Core/"

def patch(root, name):
    def sub(file, old, new):
        path = root + "/" + CORE + file
        text = open(path, encoding="utf-8-sig", newline="").read()
        assert old in text, (name, file, old)
        open(path, "w", encoding="utf-8", newline="").write(text.replace(old, new))
    if name == "nodigits":
        sub("JsonScanner.cs", "if (Arm.Neon.IsNeonSupported && length - index", "if (false && length - index")
    elif name == "window":
        sub("JsonScanner.cs", "if (next - index <= default(TUnits).UnitsPerChunk", "if (false")
    elif name.startswith("len"):
        sub("JsonStringLength.cs", "NeonMinimumUnits = 16", "NeonMinimumUnits = " + name[3:])
    elif name == "noflat":
        sub("JsonStructuralIndexer.cs", "count > DenseThresholdNeon", "count > 64")
    elif name.startswith("flat"):
        sub("JsonStructuralIndexer.cs", "count > DenseThresholdNeon", "count > " + name[4:])
    elif name == "rev":
        # One rbit per block, then clz per bit, instead of rbit + clz per bit
        path = root + "/" + CORE + "JsonStructuralIndexer.cs"
        text = open(path, encoding="utf-8-sig", newline="").read()
        start = text.index("internal static uint* FlattenBits(")
        end = text.index("return output + count;", start)
        body = text[start:end]
        body = body.replace("{", "{ bits = math.reversebits(bits);", 1).replace("math.tzcnt(bits)", "math.lzcnt(bits)")
        body = body.replace("bits &= bits - 1;", "bits &= ~(0x8000_0000_0000_0000UL >> math.lzcnt(bits));")
        open(path, "w", encoding="utf-8", newline="").write(text[:start] + body + text[end:])
    else:
        raise SystemExit("unknown patch " + name)

project = sys.argv[1]
shutil.rmtree(project + "/Assets/Variants", ignore_errors=True)
link = []
for spec in sys.argv[2:]:
    name, source = spec.split("=", 1)
    # A drive letter's colon isn't the separator
    folder, _, patches = source.partition(":") if source[1:2] != ":" else (
        source[:2] + source[2:].partition(":")[0], "", source[2:].partition(":")[2])
    target = f"{project}/Assets/Variants/{name}"
    shutil.copytree(folder, target, ignore=shutil.ignore_patterns("*.meta"))
    for p in filter(None, patches.split(",")):
        patch(target, p)
    template = open(HERE + "/BenchVariant.cs.template", encoding="utf-8-sig", newline="").read()
    has_try_compile = os.path.exists(target + "/Schema/NativeJsonSchema.Compile.cs")
    with open(target + "/BenchVariant.cs", "w", encoding="utf-8", newline="") as f:
        f.write(("#define TRY_COMPILE\n" if has_try_compile else "") + template)
    for base, _, files in os.walk(target):
        for f in files:
            path = os.path.join(base, f)
            text = open(path, encoding="utf-8-sig", newline="").read().replace("Saesentsessis.Json.Schema", name + ".Json.Schema")
            if f.endswith(".asmdef"):
                text = text.replace('"Unity.Burst",', '"Unity.Burst", "NeonCheck.Shared",')
                path2 = os.path.join(base, name + ".Json.Schema.Runtime.asmdef")
                os.remove(path); path = path2
            open(path, "w", encoding="utf-8", newline="").write(text)
    link.append(f'  <assembly fullname="{name}.Json.Schema.Runtime" preserve="all"/>')
open(project + "/Assets/link.xml", "w").write("<linker>\n" + "\n".join(link) + "\n</linker>\n")
print("\n".join(link))

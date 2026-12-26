"""Print a function body from a bcl --dump=Asm file.

Usage: python -I asm_body.py <all.s> <label substring> <method> [max lines]
The label is the first function label containing the substring and ".<method>(" (generic instantiations
appear as e.g. "StructuralValidator`1[[Saesentsessis.Json.Schema.Validation.Core.Utf8CodeUnits").
"""
import re
import sys

path, needle, method = sys.argv[1], sys.argv[2], sys.argv[3]
limit = int(sys.argv[4]) if len(sys.argv) > 4 else 10_000
lines = open(path, encoding="utf-8", errors="replace").read().splitlines()

start = next(i for i, line in enumerate(lines)
             if line.startswith('"') and line.endswith('":') and needle in line and ("." + method + "(") in line)
end = next(i for i in range(start, len(lines)) if lines[i].strip().startswith(".seh_endproc"))

name_noise = re.compile(r'"[^"]*?\.([A-Za-z_0-9]+)\([^"]*"')
count = 0
calls = 0
for line in lines[start + 1:end]:
    stripped = line.strip()
    if not stripped or stripped.startswith((".seh", ".cv_", "#", ".p2align")):
        continue
    if not stripped.endswith(":"):
        count += 1
        if stripped.startswith("call"):
            calls += 1
    if count <= limit:
        print(name_noise.sub(r"<\1>", line))
print(f"-- instructions: {count}, calls: {calls}")

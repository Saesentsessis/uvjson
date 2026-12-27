"""Compare two dumps of burst_dump.sh function by function: what changed, and by how many instructions.

Usage: python -I asm_diff.py <old all.s> <new all.s> [method substring]
With a method: also prints the difference of that function's code, registers and labels included.
"""
import collections
import difflib
import re
import sys

INSTANCE = re.compile(r"Characters\.(Utf8|Utf16)CodeUnits")


def functions(path):
    """{(type.method, encoding, n): [instructions]}; the same code in several libraries counts once."""
    lines = open(path, encoding="utf-8", errors="replace").read().splitlines()
    found, name, body = collections.OrderedDict(), None, []
    labels = {}

    def close():
        if name is None:
            return
        n = 0
        while found.get((*name, n), body) != body:
            n += 1
        found[(*name, n)] = body

    for line in lines:
        if line.startswith('"') and line.endswith('":') and ".L" not in line[:4]:
            close()
            label = line[1:-2].split(" -> ")[0]
            head = label.split("(")[0]
            short = re.sub(r"`\d\[\[.*\]\]", "", head)
            short = re.sub(r", (Saesentsessis|Unity|mscorlib)[^.]*(\.[^.,]*)*?, Version=[^,]*, Culture=neutral, PublicKeyToken=\w+", "", short)
            units = INSTANCE.search(label)
            name, body, labels = (".".join(short.split(".")[-2:]), units.group(1) if units else "-"), [], {}
            continue
        code = line.split("#")[0].split("//")[0].strip()
        if name is None or not code or code.startswith((".seh", ".cv_", ".p2align", ".size", ".type", ".cfi", ".section", ".globl", ".def", ".scl", ".endef", ".text")):
            if code.startswith((".seh_endproc", ".cfi_endproc", ".size")):
                close()
                name = None
            continue
        # Local labels by the order in which they appear
        code = re.sub(r"\.L\w+", lambda m: ".L%d" % labels.setdefault(m.group(0), len(labels)), code)
        code = re.sub(r'"[^"]*?\.([A-Za-z_0-9]+)\([^"]*"', r"<\1>", code)
        body.append(re.sub(r"\s+", " ", code))
    close()
    return found


def count(body):
    return sum(1 for code in body if not code.endswith(":"))


old, new = functions(sys.argv[1]), functions(sys.argv[2])
only = sys.argv[3] if len(sys.argv) > 3 else None

print(f"{len(old)} functions before, {len(new)} now, {sum(old.get(key) == body for key, body in new.items())} of them identical")

for key in list(old) + [key for key in new if key not in old]:
    a, b = old.get(key), new.get(key)
    if a == b or (only and only not in key[0]):
        continue
    print(f"{key[0]} [{key[1]}]{'' if key[2] == 0 else ' #' + str(key[2])}: " +
          f"{'-' if a is None else count(a)} -> {'-' if b is None else count(b)}")
    if only and a and b:
        print("\n".join("    " + line for line in difflib.unified_diff(a, b, lineterm="", n=2)))

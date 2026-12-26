"""Hardware-counter samples of one benchmark process, per function and per instruction.

Input: an xperf dumper text file made with symbols, e.g.
    set _NT_SYMBOL_PATH=<project>\\Library\\BurstCache\\JIT
    xperf -i case.etl -o case.txt -symbols -a dumper
Usage:
    python -I analyze.py <case.txt> <pid> <out.txt> [--functions N] [--intervals cycles,instructions,mispredicts,llc]
It writes a table of the process's functions (samples, estimated events, IPC, mispredictions per 1000 instructions)
and, for the N hottest functions in Burst JIT DLLs, their dumpbin disassembly with the samples on each instruction.
Samples come from counter-overflow interrupts without PEBS, so they skid: a sample usually lands on an instruction
shortly after the one that caused the event.
"""

import argparse
import collections
import os
import re
import subprocess
import sys

DUMPBIN = r"C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Tools\MSVC\14.44.35207\bin\Hostx64\x64\dumpbin.exe"
SOURCES = ["UnhaltedCoreCycles", "InstructionRetired", "BranchMispredictsRetired", "LLCMisses"]
SHORT = {"UnhaltedCoreCycles": "cyc", "InstructionRetired": "ins", "BranchMispredictsRetired": "mis", "LLCMisses": "llc"}
IMAGE = re.compile(r'^\s*I-(?:DC)?Start,\s*\d+,\s*.*?\(\s*(\d+)\),\s*(0x[0-9a-f]+),\s*(0x[0-9a-f]+),\s*0x[0-9a-f]+,\s*'
                   r'0x[0-9a-f]+,\s*(0x[0-9a-f]+),\s*"([^"]*)"')
DISASM = re.compile(r"^\s+([0-9A-F]{16}): ((?:[0-9A-F]{2} )+)\s*(.*)$")
LABEL = re.compile(r"^(\S.*):$")


def parse(path, pid):
    images = {}
    samples = collections.Counter()  # (pc, source) -> count
    names = {}  # pc -> Image!Function

    with open(path, "r", encoding="utf-8", errors="replace") as dump:
        for line in dump:
            stripped = line.lstrip()

            if stripped.startswith("PmcInterrupt,"):
                if "(%d)" % pid not in line.replace(" ", ""):
                    continue

                head = [field.strip() for field in line.split(",", 6)]
                tail = [field.strip() for field in head[6].rsplit(",", 2)]

                if len(tail) < 3 or tail[1] not in SOURCES:
                    continue

                pc = int(head[4], 16)
                samples[(pc, tail[1])] += 1
                names.setdefault(pc, tail[0])
            elif stripped.startswith("I-Start,") or stripped.startswith("I-DCStart,"):
                match = IMAGE.match(line)

                if match and int(match.group(1)) == pid:
                    base, end, default, file = int(match.group(2), 16), int(match.group(3), 16), int(match.group(4), 16), match.group(5)
                    images[base] = (end, default, file)

    return images, samples, names


def function_of(name):
    return name if "!" in name else name + "!?"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("dump")
    parser.add_argument("pid", type=int)
    parser.add_argument("out")
    parser.add_argument("--functions", type=int, default=4)
    parser.add_argument("--intervals", default="100003,100003,4099,4099")
    args = parser.parse_args()

    intervals = dict(zip(SOURCES, [int(value) for value in args.intervals.split(",")]))
    images, samples, names = parse(args.dump, args.pid)

    per_function = collections.defaultdict(collections.Counter)
    for (pc, source), count in samples.items():
        per_function[function_of(names[pc])][source] += count

    total = collections.Counter()
    for counts in per_function.values():
        total.update(counts)

    out = []
    out.append("Process %d: %s" % (args.pid, ", ".join("%s %d samples" % (SHORT[s], total[s]) for s in SOURCES)))
    out.append("")
    out.append("%9s %9s %7s %7s %5s %7s  %s" % ("cyc", "ins", "mis", "llc", "IPC", "mis/ki", "function"))

    ranked = sorted(per_function.items(), key=lambda item: -item[1]["UnhaltedCoreCycles"])
    for function, counts in ranked[:40]:
        cycles = counts["UnhaltedCoreCycles"] * intervals["UnhaltedCoreCycles"]
        instructions = counts["InstructionRetired"] * intervals["InstructionRetired"]
        mispredicts = counts["BranchMispredictsRetired"] * intervals["BranchMispredictsRetired"]
        ipc = instructions / cycles if cycles else 0
        per_ki = 1000.0 * mispredicts / instructions if instructions else 0
        out.append("%9d %9d %7d %7d %5.2f %7.2f  %s" % (counts["UnhaltedCoreCycles"], counts["InstructionRetired"],
                   counts["BranchMispredictsRetired"], counts["LLCMisses"], ipc, per_ki, function[-150:]))

    # Disassembly of the hottest Burst functions, with samples per instruction
    burst = [function for function, _ in ranked if re.match(r"[0-9a-f]{32}\.dll!", function)][:args.functions]
    disassembled = {}

    for function in burst:
        pcs = [pc for pc in names if function_of(names[pc]) == function]
        base = max(b for b in images if b <= pcs[0] and pcs[0] < images[b][0])
        end, default, file = images[base]

        if file not in disassembled:
            listing = subprocess.run([DUMPBIN, "/disasm", "/nologo", file], capture_output=True, text=True).stdout
            headers = subprocess.run([DUMPBIN, "/headers", "/nologo", file], capture_output=True, text=True).stdout
            preferred = int(re.search(r"^\s*([0-9A-F]+) image base", headers, re.M).group(1), 16)
            disassembled[file] = (listing.splitlines(), preferred)

        # The trace's DefaultBase is the relocated load address; dumpbin lists addresses at the preferred base
        lines, default = disassembled[file]
        hits = collections.defaultdict(collections.Counter)
        for (pc, source), count in samples.items():
            if function_of(names[pc]) == function:
                hits[pc - base + default][source] += count

        lo, hi = min(hits), max(hits)
        out.append("")
        out.append("=" * 120)
        out.append(function)
        out.append("%s, instructions %x-%x" % (os.path.basename(file), lo, hi))
        out.append("%6s %6s %5s %5s  %s" % ("cyc", "ins", "mis", "llc", "instruction"))

        # Print from the label before the first hit to the label after the last
        start = next(i for i, line in enumerate(lines) if (m := DISASM.match(line)) and int(m.group(1), 16) >= lo)
        while start > 0 and LABEL.match(lines[start - 1]) is None:
            start -= 1
        index = start
        while index < len(lines):
            line = lines[index]
            match = DISASM.match(line)

            if match:
                address = int(match.group(1), 16)
                if address > hi and LABEL.match(lines[index - 1] if index else ""):
                    break
                counts = hits.get(address, collections.Counter())
                cells = ["%6d" % counts[s] if counts[s] else "%6s" % "" for s in SOURCES[:2]]
                cells += ["%5d" % counts[s] if counts[s] else "%5s" % "" for s in SOURCES[2:]]
                out.append("%s  %x: %s" % (" ".join(cells), address, match.group(3)))
            elif LABEL.match(line):
                if index > start and DISASM.match(lines[index - 1] or "") and index + 1 < len(lines):
                    nxt = DISASM.match(lines[index + 1])
                    if nxt and int(nxt.group(1), 16) > hi:
                        break
                out.append(line)
            index += 1

    with open(args.out, "w", encoding="utf-8", newline="\n") as handle:
        handle.write("\n".join(out) + "\n")


if __name__ == "__main__":
    sys.exit(main())

"""Table of a NeonBench log: rows.py <core> <logs...>. Best MB/s per version over all logs, and each against the first version."""
import re,sys
r={}; names=[]
for p in sys.argv[2:]:
    for l in open(p,encoding="utf-8",errors="replace"):
        m=re.search(r"NEONBENCH row (\S+)",l)
        if m:
            c,i,k,v,b,md,ns=m[1].split("|")
            if v not in names: names.append(v)
            if c==sys.argv[1]: r.setdefault((i,k),{}).setdefault(v,[]).append(float(b))
print("input         kind        "+" ".join(f"{n:>9}" for n in names)+"   against the first")
for (i,k),x in r.items():
    b={v:max(x[v]) for v in names if v in x}; f=next(iter(b.values()))
    print(f"{i:14}{k:12}"+" ".join(f"{b[v]:9.0f}" if v in b else " "*9 for v in names)+"   "+" ".join(f"{v[1:]} {100*(b[v]/f-1):+.0f}%" for v in list(b)[1:]))

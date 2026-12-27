import json,random,sys,os,struct
W=sys.argv[1]; root="M:/Unity/Projects/uvjson/"; R=random.Random(7); U=random.Random(64); SIZE=400_000
rd=lambda p: open(root+p,encoding="utf-8-sig").read()
D="uvjson/Assets/Data/"; E="External/simdjson-data/jsonexamples/"
rec=rd(D+"Monkey.json").strip(); assert rec[0]=="["
def rep(t):
    inner=t.strip()[1:-1]; return "["+",".join([inner]*max(1,SIZE//len(inner)))+"]"
def build(gen):
    out=[];n=0
    while n<SIZE: s=gen(); out.append(s); n+=len(s)+1
    return "["+",".join(out)+"]"
L="abcdefghijklmnopqrstuvwxyz"
def text(a,b,esc,non):
    o='"'
    for _ in range(R.randint(a,b)):
        k=R.random(); o+= R.choice(['\\n','\\"','\\\\','\\u00e9']) if k<esc else R.choice("éЖ日😀") if k<esc+non else R.choice(L)
    return o+'"'
m=rd(D+"Monkey.uvjsonschema"); mk=rep(rec)
docs={
"monkey":(m,mk),"pretty":(m,json.dumps(json.loads(mk),indent=2,ensure_ascii=False)),
"int64":("[ #number ]",rep(rd(D+"Int64_array_x1024_full_range.json"))),
"int64limits":("[ #number(min: -9223372036854775807, max: 9223372036854775806) ]",rep(rd(D+"Int64_array_x1024_full_range.json"))),
"uint64":("[ #number(min: 0, max: 18446744073709551615) ]",build(lambda:str(U.getrandbits(64)))),
"smalllimits":("[ #number(min: 0, max: 99999) ]",build(lambda:str(U.randint(0,9999)))),
"smalluint":("[ #number(min: 0, max: 18446744073709551615) ]",build(lambda:str(U.randint(0,9999)))),
"mixedlimits":("[ #number(min: 0, max: 999999999999999999) ]",build(lambda:str(U.randrange(10**U.randint(1,18))))),
"mixeduint":("[ #number(min: 0, max: 18446744073709551615) ]",build(lambda:str(U.randrange(10**U.randint(1,18))))),
"smallints":("[ #number ]",build(lambda:str(R.randint(0,9999)))),
"decimals":("[ #decimal ]",build(lambda:repr(R.uniform(-1e6,1e6)))),
"decimallimits":("[ #decimal(min: -1e6, max: 1e6) ]",build(lambda:repr(R.uniform(-1e6,1e6)))),
"mixeddecimals":("[ #decimal(min: -1e13, max: 1e13) ]",build(lambda:repr(R.uniform(-1,1)*10**R.randint(-6,11)))),
"shortdecimals":("[ #decimal(min: 0, max: 100) ]",build(lambda:str(round(R.uniform(0,99),2)))),
"strings":("[ #string ]",build(lambda:text(20,120,.06,.06))),
"stringlimits":("[ #string(min: 40, max: 128) ]",build(lambda:text(40,120,.06,.06))),
"shortlimits":("[ #string(min: 2, max: 16) ]",build(lambda:text(2,12,0,.03))),
"nonascii":("[ #string ]",build(lambda:text(20,80,0,.87))),
"shortstrings":("[ #flexible { \"a\": #string(empty: true), \"b\": #string(empty: true), \"c\": #string(empty: true) } ]",build(lambda:'{"a":%s,"b":%s,"c":%s}'%(text(0,6,0,0),text(0,6,0,0),text(0,6,0,0)))),
"nested":("[ #flexible {} ]" ,"["+",".join(["{\"n\":"+"["*40+"]"*40+"}"]*(SIZE//87))+"]"),
"config":('#flexible {}',None),
"small":('{ "id": #number(min: 0), "name": #string, "tags": [ #string ], "ok": #bool }','{"id": 12, "name": "Good Beach", "tags": ["ex", "ad"], "ok": true}'),
}
# A remote config of about 6 KB: settings, a few nested objects, a level table
cfg={"version":"1.24.3","minVersion":118,"features":{f"feature_{i}":bool(i%3) for i in range(24)},
"economy":{f"price_{k}":{"soft":R.randint(10,9999),"hard":R.randint(1,99),"discount":round(R.random(),2)} for k in ("pack","chest","gem","skin","boost","energy")},
"levels":[{"id":i,"difficulty":round(1+i*.15,2),"rewards":[R.randint(5,500) for _ in range(3)],"boss":i%5==0,"name":f"Level {i}"} for i in range(40)],
"messages":{"welcome":"Welcome back!\nNew season is live","maintenance":None},"urls":["https://example.com/a","https://example.com/b"]}
docs["config"]=("""{ "version": #string, "minVersion": #number(min: 0), "features": #flexible {}, "economy": #flexible {},
"levels": [ { "id": #number(min: 0), "difficulty": #decimal(min: 0, max: 100), "rewards": [ #number(min: 0) ], "boss": #bool, "name": #string(min: 1, max: 32) } ],
"messages": #flexible {}, "urls": [ #string ] }""",json.dumps(cfg,ensure_ascii=False))
# Keys that don't come in the schema's order: records with shuffled keys, optional keys between required ones (the
# compiler puts them last) of which about half are there, an object with 40 keys, and mostly undeclared keys
def shuffled(o):
    if isinstance(o,dict):
        k=list(o); R.shuffle(k); return {x:shuffled(o[x]) for x in k}
    return [shuffled(x) for x in o] if isinstance(o,list) else o
docs["shuffled"]=(m,json.dumps(shuffled(json.loads(mk)),ensure_ascii=False,separators=(",",":")))
K=["id","title","subtitle","price","currency","discount","icon","banner","startTime","endTime","category","weight"]
docs["optionals"]=("[ { "+", ".join(("#optional " if i%2 else "")+f'"{k}": #number' for i,k in enumerate(K))+" } ]",
    build(lambda:json.dumps({k:R.randint(0,999) for i,k in enumerate(K) if i%2==0 or R.random()<.5},separators=(",",":"))))
WK=[f"{a}{b}" for a in ("speed","health","damage","armor","range","cooldown","energy","level") for b in ("Base","Growth","Max","Min","Cap")]
docs["wide"]=("[ { "+", ".join(f'"{k}": #number' for k in WK)+" } ]",build(lambda:json.dumps(shuffled({k:R.randint(0,999) for k in WK}),separators=(",",":"))))
SK=["id","title","price","iconUrl","enabledFrom"]
docs["smallshuffled"]=("[ { "+", ".join(f'"{k}": #number' for k in SK)+" } ]",build(lambda:json.dumps(shuffled({k:R.randint(0,999) for k in SK}),separators=(",",":"))))
docs["unknownkeys"]=('[ #flexible { "id": #number, "type": #string, "enabled": #bool } ]',
    build(lambda:json.dumps({"id":R.randint(0,99),**{f"{k}Value":R.randint(0,999) for k in K},"type":"x","enabled":True},separators=(",",":"))))
# Under 128 units, so the one-pass validator: "small" with its keys backwards, and more keys in order
docs["smallreversed"]=(docs["small"][0],'{"ok": true, "tags": ["ex", "ad"], "name": "Good Beach", "id": 12}')
docs["smallinorder"]=('{ "id": #number, "coins": #number, "level": #number, "banner": #string, "sale": #bool }','{"id":1021,"coins":250,"level":7,"banner":"winter","sale":true}')
# Undeclared keys: the same in every object, all new, one new one per object, long, and 3000 in one object
flex="[ #flexible {} ]"; J=lambda x:json.dumps(x,separators=(",",":")); word=lambda n:"".join(R.choice(L) for _ in range(n))
docs["monkeyflex"]=(flex,mk)
docs["samekeys"]=(flex,build(lambda:J({k:R.randint(0,99999) for k in K[:8]})))
docs["newkeys"]=(flex,build(lambda:J({word(R.randint(4,12)):R.randint(0,99999) for _ in range(8)})))
docs["singlekey"]=(flex,build(lambda:J({word(8):R.randint(0,99999)})))
docs["longnew"]=(flex,build(lambda:J({word(24):R.randint(0,99999) for _ in range(10)})))
docs["idmap"]=("#flexible {}",J({f"item_{i:05}":R.randint(0,99999) for i in range(3000)}))
# #unique: 3000 elements in one array (the hash table), and arrays of 10 (compared directly)
docs["uniquestrings"]=("#unique [ #string ]",J([word(10) for _ in range(3000)]))
docs["uniquenumbers"]=("#unique [ #number ]",J(R.sample(range(10**6),3000)))
docs["uniqueid"]=('#unique(id) [ { "id": #string, "n": #number } ]',J([{"id":f"item{i:05}","n":R.randint(0,99999)} for i in range(3000)]))
docs["uniqueshort"]=("[ #unique [ #string ] ]",build(lambda:J([word(R.randint(4,12)) for _ in range(10)])))
# The fields of a C# class: int, short, byte and long, with the limits their types give them
IK={"id":(-2**31,2**31-1,99999),"level":(0,255,99),"score":(-2**31,2**31-1,10**7),"x":(-32768,32767,-999),"y":(-32768,32767,-999),"coins":(-2**31,2**31-1,5000),"time":(-2**63,2**63-1,1900000000000)}
docs["intrecords"]=("[ #flexible { "+", ".join(f'"{k}": #number(min: {a}, max: {b})' for k,(a,b,_) in IK.items())+" } ]",
    build(lambda:J({k:U.randint(0,m) if m>0 else U.randint(m,-m) for k,(_,_,m) in IK.items()})))
for n in ("twitter","citm_catalog","canada"): docs[n]=("#flexible {}",rd(E+n+".json"))
# Schemas to compile: without a schema of their own
def records(n):
    return "{\n"+",\n".join(f'\t"record_{i}": {{\n'+",\n".join(f'\t\t{"#optional " if j%4==3 else ""}"field_{i%50}_{j}": '+
        ("#number(min: 0)","#string","#bool","#decimal(min: 0, max: 100)","[ #string(min: 1, max: 32) ]","#number","#string(empty: true)","#any")[j] for j in range(8))+"\n\t}" for i in range(n))+"\n}"
docs["compilemonkey"]=("",m); docs["compileexample"]=("",rd(D+"Example.uvjsonschema"))
docs["compile200"]=("",records(200)); docs["compile2000"]=("",records(2000))
# python make_inputs.py <copy> [name,name]: only these
if len(sys.argv)>2: docs={n:docs[n] for n in sys.argv[2].split(",")}
with open(W+"/Assets/Resources/bench.bytes","wb") as f:
    f.write(struct.pack("<i",len(docs)))
    for n,(s,d) in docs.items():
        if s: json.loads(d)
        for b in (n.encode(),s.encode(),d.encode()): f.write(struct.pack("<i",len(b))+b)
        print(n,len(d.encode()))

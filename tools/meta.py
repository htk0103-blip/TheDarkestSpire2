# meta.py — sts2.dll(.NET) 메타데이터 간이 조회 도구 (디컴파일러 없이 형식/메서드 목록 확인용)
# 사용법 (게임 dll 경로를 첫 인자로):
#   python meta.py <sts2.dll> __types__                  → 모든 형식 이름 출력
#   python meta.py <sts2.dll> __dumpsigs__               → 현재 폴더에 sigs.txt (모든 메서드 시그니처)
#   python meta.py <sts2.dll> __index__                  → 현재 폴더에 index.json (형식별 메서드/필드)
#   python meta.py <sts2.dll> __sig__ NCreature [메서드...]  → 해당 형식의 메서드 시그니처
#   python meta.py <sts2.dll> __params__ NCreature::StartDeathAnim  → 매개변수 이름 (Harmony 패치용)

import struct,sys
data=open(sys.argv[1],'rb').read()
pe=struct.unpack_from('<I',data,0x3c)[0]
nsec=struct.unpack_from('<H',data,pe+6)[0]; optsz=struct.unpack_from('<H',data,pe+20)[0]
opt=pe+24; magic=struct.unpack_from('<H',data,opt)[0]
ddoff=opt+(96 if magic==0x10b else 112)
secs=[]; so=opt+optsz
for i in range(nsec):
    o=so+i*40; va,vs,raw,rp=struct.unpack_from('<IIII',data,o+8)[0:4] if False else (struct.unpack_from('<I',data,o+12)[0],struct.unpack_from('<I',data,o+8)[0],struct.unpack_from('<I',data,o+16)[0],struct.unpack_from('<I',data,o+20)[0])
    secs.append((va,vs,raw,rp))
def rva(r):
    for va,vs,raw,rp in secs:
        if va<=r<va+max(vs,raw): return r-va+rp
cli_rva=struct.unpack_from('<I',data,ddoff+14*8)[0]
cli=rva(cli_rva)
md_rva=struct.unpack_from('<I',data,cli+8)[0]; md=rva(md_rva)
ver_len=struct.unpack_from('<I',data,md+12)[0]
p=md+16+ver_len; nstreams=struct.unpack_from('<H',data,p+2)[0]; p+=4
streams={}
for i in range(nstreams):
    off,size=struct.unpack_from('<II',data,p); p+=8
    e=data.index(b'\0',p); name=data[p:e].decode(); p=(e+4)&~3
    streams[name]=(md+off,size)
tb=streams['#~'][0]
heapsizes=data[tb+6]; valid=struct.unpack_from('<Q',data,tb+8)[0]
rows={}; p=tb+24
for i in range(64):
    if valid>>i&1: rows[i]=struct.unpack_from('<I',data,p)[0]; p+=4
si=4 if heapsizes&1 else 2; gi=4 if heapsizes&2 else 2; bi=4 if heapsizes&4 else 2
def idx(t): return 4 if rows.get(t,0)>0xFFFF else 2
def cidx(tables,bits):
    m=max(rows.get(t,0) for t in tables); return 2 if m < (1<<(16-bits)) else 4
TDOR=cidx([2,1,0x1b],2); RS=cidx([0,0x1a,0x23,1],2); MRP=cidx([2,1,0x1a,6,0x1b],3)
HC=cidx([4,8,0x17],2)
# row sizes for tables 0..8
sizes={0:2+si+gi*3,1:RS+si+si,2:4+si+si+TDOR+idx(4)+idx(6),3:idx(4),4:2+si+bi,5:idx(6),6:4+2+2+si+bi+idx(8),7:idx(8),8:2+2+si}
off={}; p2=p
for t in sorted(rows):
    if t>8: break
    off[t]=p2; p2+=rows[t]*sizes[t]
strs=streams['#Strings'][0]
def s(i):
    e=data.index(b'\0',strs+i); return data[strs+i:e].decode()
def rd(o,n): return struct.unpack_from('<H' if n==2 else '<I',data,o)[0]
types=[]
for r in range(rows[2]):
    o=off[2]+r*sizes[2]; flags=rd(o,4); nm=s(rd(o+4,si)); ns=s(rd(o+4+si,si)); ml=rd(o+4+si*2+TDOR+idx(4),idx(6))
    types.append((ns,nm,ml))
blob=streams['#Blob'][0]
target=sys.argv[2:]
for r in range(rows[6]):
    o=off[6]+r*sizes[6]; flags=rd(o+6,2); nm=s(rd(o+8,si))
    if nm in target:
        owner=None
        for i,(ns,tn,ml) in enumerate(types):
            nxt=types[i+1][2] if i+1<len(types) else 1<<30
            if ml<=r+1<nxt: owner=f"{ns}.{tn}"
        sig=rd(o+8+si,bi); b=blob+sig; ln=data[b]; sb=data[b+1:b+1+ln]
        print(nm, 'owner=',owner,'static=',bool(flags&0x10),'sigbytes=',sb.hex(), 'paramcount=',sb[1] if sb[0]&0x10==0 else sb[2])
if target==['__types__']:
    for ns,tn,ml in types: print(ns+'.'+tn)
if target==['__index__']:
    import json
    fields=[]
    for r in range(rows[4]):
        o=off[4]+r*sizes[4]; fields.append(s(rd(o+2,si)))
    meths=[]
    for r in range(rows[6]):
        o=off[6]+r*sizes[6]; meths.append(s(rd(o+8,si)))
    out={}
    for i,(ns,tn,ml) in enumerate(types):
        o=off[2]+i*sizes[2]; fl=rd(o+4+si*2+TDOR,idx(4))
        if i+1<len(types):
            o2=off[2]+(i+1)*sizes[2]; fl2=rd(o2+4+si*2+TDOR,idx(4)); ml2=types[i+1][2]
        else: fl2=len(fields)+1; ml2=len(meths)+1
        key=tn
        d=out.setdefault(key,{'ns':[], 'm':set(),'f':set()})
        d['ns'].append(ns)
        d['m'].update(meths[ml-1:ml2-1]); d['f'].update(fields[fl-1:fl2-1])
    json.dump({k:{'ns':v['ns'],'m':sorted(v['m']),'f':sorted(v['f'])} for k,v in out.items()},open('index.json','w'))
    print(len(out))
def tref_name(coded):
    tag=coded&3; i=coded>>2
    if tag==0: ns,tn,_=types[i-1]; return tn
    if tag==1:
        o=off[1]+(i-1)*sizes[1]; return s(rd(o+RS,si))
    return 'TypeSpec#%d'%i
def cu(b,p):
    x=b[p]
    if x&0x80==0: return x,p+1
    if x&0xC0==0x80: return ((x&0x3f)<<8)|b[p+1],p+2
    return ((x&0x1f)<<24)|(b[p+1]<<16)|(b[p+2]<<8)|b[p+3],p+4
E_={1:'void',2:'bool',3:'char',4:'sbyte',5:'byte',6:'short',7:'ushort',8:'int',9:'uint',0xa:'long',0xb:'ulong',0xc:'float',0xd:'double',0xe:'string',0x18:'IntPtr',0x1c:'object'}
def ty(b,p):
    e=b[p]; p+=1
    if e in E_: return E_[e],p
    if e in (0x11,0x12):
        c,p=cu(b,p); return tref_name(c),p
    if e==0x15:
        g,p=ty(b,p); n,p=cu(b,p); args=[]
        for _ in range(n):
            a,p=ty(b,p); args.append(a)
        return g+'<'+','.join(args)+'>',p
    if e==0x1d:
        a,p=ty(b,p); return a+'[]',p
    if e in (0x13,0x1e):
        n,p=cu(b,p); return ('!' if e==0x13 else '!!')+str(n),p
    if e==0x10:
        a,p=ty(b,p); return 'ref '+a,p
    return '?%x'%e,p
def msig(b):
    p=0; cc=b[p]; p+=1
    if cc&0x10: _,p=cu(b,p)
    n,p=cu(b,p); r,p=ty(b,p); ps=[]
    for _ in range(n):
        a,p=ty(b,p); ps.append(a)
    return r+' ('+', '.join(ps)+')'
if target and target[0]=='__sig__':
    owner_want=target[1]; names=target[2:]
    for r in range(rows[6]):
        o=off[6]+r*sizes[6]; nm=s(rd(o+8,si))
        if names and nm not in names: continue
        owner=None
        for i,(ns,tn,ml) in enumerate(types):
            nxt=types[i+1][2] if i+1<len(types) else 1<<30
            if ml<=r+1<nxt: owner=tn
        if owner!=owner_want: continue
        sig=rd(o+8+si,bi); b=blob+sig; ln,pp=cu(data,b); sb=data[pp:pp+ln]
        try: print(nm, msig(sb), 'static' if rd(o+6,2)&0x10 else '')
        except Exception as ex: print(nm,'?',ex)
    for r in range(rows[4]):
        o=off[4]+r*sizes[4]; nm=s(rd(o+2,si))
        # field owner
        pass
if target==['__dumpsigs__']:
    import bisect
    starts=[ml for _,_,ml in types]
    out=open('sigs.txt','w')
    for r in range(rows[6]):
        o=off[6]+r*sizes[6]; nm=s(rd(o+8,si))
        i=bisect.bisect_right(starts,r+1)-1
        # skip types with empty method lists (same start) -> bisect_right picks last with start<=r+1 which is correct owner
        ns,tn,_=types[i]
        sig=rd(o+8+si,bi); b=blob+sig; ln,pp=cu(data,b); sb=data[pp:pp+ln]
        try: sg=msig(sb)
        except Exception as ex: sg='?'
        out.write(f"{ns}.{tn}::{nm} {sg}{' static' if rd(o+6,2)&0x10 else ''}\n")
    out.close(); print('ok')
if target and target[0]=='__params__':
    import bisect
    starts=[ml for _,_,ml in types]
    want=target[1:]
    for r in range(rows[6]):
        o=off[6]+r*sizes[6]; nm=s(rd(o+8,si))
        i=bisect.bisect_right(starts,r+1)-1; tn=types[i][1]
        if f"{tn}::{nm}" not in want: continue
        pl=rd(o+8+si+bi,idx(8))
        pl2=rd(off[6]+(r+1)*sizes[6]+8+si+bi,idx(8)) if r+1<rows[6] else rows[8]+1
        names=[]
        for p in range(pl,pl2):
            po=off[8]+(p-1)*sizes[8]; names.append((rd(po+2,2),s(rd(po+4,si))))
        print(tn,nm,names)

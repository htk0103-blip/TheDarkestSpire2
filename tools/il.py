# il.py — sts2.dll 메서드의 IL(중간 언어) 디스어셈블러 (디컴파일러 대용)
# 사용법:
#   python il.py <sts2.dll> find "<정규식>"   → 이름이 맞는 메서드 목록 (예: "NFoolCombatUi::")
#   python il.py <sts2.dll> dis  "<정규식>"   → 해당 메서드들의 IL 출력 (호출/문자열/필드 토큰 해석 포함)
#   python il.py <sts2.dll> refs "<정규식>"   → IL에서 해당 토큰(메서드/필드/문자열)을 참조하는 메서드 찾기
# 비동기 메서드 본문은 "<형식>/<메서드명>d__N::MoveNext" 에 있음
# 정식 디컴파일러(ilspycmd)를 설치했다면 그쪽이 훨씬 읽기 쉬움

import struct, sys, re, pickle, os

class MD:
    def __init__(self, path):
        d = self.data = open(path, 'rb').read()
        pe = struct.unpack_from('<I', d, 0x3c)[0]
        nsec = struct.unpack_from('<H', d, pe + 6)[0]
        optsz = struct.unpack_from('<H', d, pe + 20)[0]
        opt = pe + 24
        magic = struct.unpack_from('<H', d, opt)[0]
        ddoff = opt + (96 if magic == 0x10b else 112)
        self.secs = []
        so = opt + optsz
        for i in range(nsec):
            o = so + i * 40
            vs, va, raw, rp = struct.unpack_from('<IIII', d, o + 8)
            self.secs.append((va, vs, raw, rp))
        cli = self.rva(struct.unpack_from('<I', d, ddoff + 14 * 8)[0])
        md = self.rva(struct.unpack_from('<I', d, cli + 8)[0])
        ver_len = struct.unpack_from('<I', d, md + 12)[0]
        p = md + 16 + ver_len
        nstreams = struct.unpack_from('<H', d, p + 2)[0]
        p += 4
        self.streams = {}
        for i in range(nstreams):
            off, size = struct.unpack_from('<II', d, p); p += 8
            e = d.index(b'\0', p); name = d[p:e].decode(); p = (e + 4) & ~3
            self.streams[name] = (md + off, size)
        tb = self.streams['#~'][0]
        hs = d[tb + 6]
        valid = struct.unpack_from('<Q', d, tb + 8)[0]
        self.rows = {}
        p = tb + 24
        for i in range(64):
            if valid >> i & 1:
                self.rows[i] = struct.unpack_from('<I', d, p)[0]; p += 4
        S = 4 if hs & 1 else 2; G = 4 if hs & 2 else 2; B = 4 if hs & 4 else 2
        R = self.rows
        def T(t): return ('i', 4 if R.get(t, 0) > 0xFFFF else 2)
        def C(tables, bits):
            m = max(R.get(t, 0) for t in tables)
            return ('c', 2 if m < (1 << (16 - bits)) else 4)
        s = ('s', S); g = ('g', G); b = ('b', B); u2 = ('u', 2); u4 = ('u', 4); u1 = ('u', 1)
        TDOR = C([2, 1, 0x1b], 2); RS = C([0, 0x1a, 0x23, 1], 2)
        MRP = C([2, 1, 0x1a, 6, 0x1b], 3); HC = C([4, 8, 0x17], 2)
        HCA = C([6, 4, 1, 2, 8, 9, 10, 0, 14, 0x17, 0x14, 0x11, 0x1a, 0x1b, 0x20, 0x23, 0x26, 0x27, 0x28, 0x2a, 0x2c, 0x2b], 5)
        CAT = C([6, 10], 3); HFM = C([4, 8], 1); HDS = C([2, 6, 0x20], 2)
        HS = C([0x14, 0x17], 1); MDOR = C([6, 10], 1); MF = C([4, 6], 1)
        IMPL = C([0x26, 0x23, 0x27], 2); TOMD = C([2, 6], 1)
        sch = {
            0: [u2, s, g, g, g], 1: [RS, s, s], 2: [u4, s, s, TDOR, T(4), T(6)], 3: [T(4)],
            4: [u2, s, b], 5: [T(6)], 6: [u4, u2, u2, s, b, T(8)], 7: [T(8)], 8: [u2, u2, s],
            9: [T(2), TDOR], 10: [MRP, s, b], 11: [u2, HC, b], 12: [HCA, CAT, b], 13: [HFM, b],
            14: [u2, HDS, b], 15: [u2, u4, T(2)], 16: [u4, T(4)], 17: [b], 18: [T(2), T(0x14)],
            19: [T(0x14)], 20: [u2, s, TDOR], 21: [T(2), T(0x17)], 22: [T(0x17)], 23: [u2, s, b],
            24: [u2, T(6), HS], 25: [T(2), MDOR, MDOR], 26: [s], 27: [b], 28: [u2, MF, s, T(0x1a)],
            29: [u4, T(4)], 30: [u4, u4], 31: [u4], 32: [u4, u2, u2, u2, u2, u4, b, s, s], 33: [u4],
            34: [u4, u4, u4], 35: [u2, u2, u2, u2, u4, b, s, s, b], 36: [u4, T(0x23)], 37: [u4, u4, u4, T(0x23)],
            38: [u4, s, b], 39: [u4, u4, s, s, IMPL], 40: [u4, u4, s, IMPL], 41: [T(2), T(2)],
            42: [u2, u2, TOMD, s], 43: [MDOR, b], 44: [T(0x2a), TDOR],
        }
        self.tables = {}
        for t in sorted(R):
            cols = sch[t]
            rs = sum(c[1] for c in cols)
            lst = []
            for r in range(R[t]):
                o = p + r * rs; row = []
                for kind, sz in cols:
                    v = d[o] if sz == 1 else struct.unpack_from('<H' if sz == 2 else '<I', d, o)[0]
                    if kind == 's': v = self.str(v)
                    row.append(v); o += sz
                lst.append(row)
            self.tables[t] = lst
            p += R[t] * rs
        # type of each method / field
        tds = self.tables[2]
        self.mowner = {}; self.fowner = {}
        nm = R.get(6, 0); nf = R.get(4, 0)
        for i, td in enumerate(tds):
            ms = td[5]; me = tds[i + 1][5] if i + 1 < len(tds) else nm + 1
            for m in range(ms, me): self.mowner[m] = i + 1
            fs = td[4]; fe = tds[i + 1][4] if i + 1 < len(tds) else nf + 1
            for f in range(fs, fe): self.fowner[f] = i + 1
        self.nested = {r[0]: r[1] for r in self.tables.get(41, [])}

    def rva(self, r):
        for va, vs, raw, rp in self.secs:
            if va <= r < va + max(vs, raw): return r - va + rp
    def str(self, i):
        b0 = self.streams['#Strings'][0]
        e = self.data.index(b'\0', b0 + i)
        return self.data[b0 + i:e].decode('utf-8', 'replace')
    def us(self, i):
        b0 = self.streams['#US'][0] + i
        n, hl = self.blen(b0)
        return self.data[b0 + hl:b0 + hl + n - 1].decode('utf-16-le', 'replace')
    def blen(self, o):
        d = self.data
        if d[o] & 0x80 == 0: return d[o], 1
        if d[o] & 0xC0 == 0x80: return ((d[o] & 0x3f) << 8) | d[o + 1], 2
        return ((d[o] & 0x1f) << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3], 4
    def tdname(self, i):
        td = self.tables[2][i - 1]
        n = (td[2] + '.' if td[2] else '') + td[1]
        if i in self.nested: n = self.tdname(self.nested[i]) + '/' + td[1]
        return n
    def trname(self, i):
        tr = self.tables[1][i - 1]
        return (tr[2] + '.' if tr[2] else '') + tr[1]
    def tdor(self, v):
        tag = v & 3; i = v >> 2
        return [self.tdname, self.trname, lambda x: 'TypeSpec#%d' % x][tag](i) if tag < 3 else '?'
    def tok(self, t):
        tb = t >> 24; i = t & 0xFFFFFF
        try:
            if tb == 0x70: return '"' + self.us(i).replace('\n', '\\n') + '"'
            if tb == 0x02: return self.tdname(i)
            if tb == 0x01: return self.trname(i)
            if tb == 0x1b: return 'TypeSpec#%d' % i
            if tb == 0x06: return self.tdname(self.mowner[i]) + '::' + self.tables[6][i - 1][3]
            if tb == 0x04: return self.tdname(self.fowner[i]) + '::' + self.tables[4][i - 1][1]
            if tb == 0x0a:
                mr = self.tables[10][i - 1]; cls = mr[0]; tag = cls & 7; ci = cls >> 3
                if tag == 0: pn = self.tdname(ci)
                elif tag == 1: pn = self.trname(ci)
                elif tag == 3: pn = self.tok(0x06000000 | ci)
                elif tag == 4: pn = self.typespec(ci)
                else: pn = '?'
                return pn + '::' + mr[1]
            if tb == 0x2b:
                ms = self.tables[43][i - 1]; m = ms[0]
                base = self.tok((0x06000000 if m & 1 == 0 else 0x0a000000) | (m >> 1))
                o = self.streams['#Blob'][0] + ms[1]
                n, hl = self.blen(o); o += hl
                args = []
                if self.data[o] == 0x0a:
                    o += 1; cnt, l = self.cint(o); o += l
                    for k in range(cnt):
                        et = self.data[o]
                        if et in (0x12, 0x11):
                            v, l = self.cint(o + 1); args.append(self.tdor(v)); o += 1 + l
                        elif et == 0x15:
                            v, l = self.cint(o + 2); args.append(self.tdor(v) + '<>'); break
                        else:
                            args.append('e%02x' % et); break
                return base + '<' + ','.join(args) + '>'
            if tb == 0x11: return 'sig#%d' % i
        except Exception as e:
            return 'tok%08x(%s)' % (t, e)
        return 'tok%08x' % t
    def typespec(self, i):
        b = self.tables[27][i - 1][0]
        o = self.streams['#Blob'][0] + b
        n, hl = self.blen(o); o += hl
        d = self.data
        if d[o] == 0x15:  # GENERICINST
            o += 2
            v, l = self.cint(o)
            return self.tdor(v) + '<>'
        return 'TypeSpec#%d' % i
    def cint(self, o):
        d = self.data
        if d[o] & 0x80 == 0: return d[o], 1
        if d[o] & 0xC0 == 0x80: return ((d[o] & 0x3f) << 8) | d[o + 1], 2
        return ((d[o] & 0x1f) << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3], 4

OP1 = {}
OP2 = {}
def _o(code, name, arg):
    (OP2 if code > 0xff else OP1)[code & 0xff] = (name, arg)
for c, n, a in [
 (0x00,'nop',''),(0x01,'break',''),(0x02,'ldarg.0',''),(0x03,'ldarg.1',''),(0x04,'ldarg.2',''),(0x05,'ldarg.3',''),
 (0x06,'ldloc.0',''),(0x07,'ldloc.1',''),(0x08,'ldloc.2',''),(0x09,'ldloc.3',''),(0x0a,'stloc.0',''),(0x0b,'stloc.1',''),
 (0x0c,'stloc.2',''),(0x0d,'stloc.3',''),(0x0e,'ldarg.s','u1'),(0x0f,'ldarga.s','u1'),(0x10,'starg.s','u1'),(0x11,'ldloc.s','u1'),
 (0x12,'ldloca.s','u1'),(0x13,'stloc.s','u1'),(0x14,'ldnull',''),(0x15,'ldc.i4.m1',''),(0x16,'ldc.i4.0',''),(0x17,'ldc.i4.1',''),
 (0x18,'ldc.i4.2',''),(0x19,'ldc.i4.3',''),(0x1a,'ldc.i4.4',''),(0x1b,'ldc.i4.5',''),(0x1c,'ldc.i4.6',''),(0x1d,'ldc.i4.7',''),
 (0x1e,'ldc.i4.8',''),(0x1f,'ldc.i4.s','i1'),(0x20,'ldc.i4','i4'),(0x21,'ldc.i8','i8'),(0x22,'ldc.r4','r4'),(0x23,'ldc.r8','r8'),
 (0x25,'dup',''),(0x26,'pop',''),(0x27,'jmp','tok'),(0x28,'call','tok'),(0x29,'calli','tok'),(0x2a,'ret',''),
 (0x2b,'br.s','b1'),(0x2c,'brfalse.s','b1'),(0x2d,'brtrue.s','b1'),(0x2e,'beq.s','b1'),(0x2f,'bge.s','b1'),(0x30,'bgt.s','b1'),
 (0x31,'ble.s','b1'),(0x32,'blt.s','b1'),(0x33,'bne.un.s','b1'),(0x34,'bge.un.s','b1'),(0x35,'bgt.un.s','b1'),(0x36,'ble.un.s','b1'),
 (0x37,'blt.un.s','b1'),(0x38,'br','b4'),(0x39,'brfalse','b4'),(0x3a,'brtrue','b4'),(0x3b,'beq','b4'),(0x3c,'bge','b4'),
 (0x3d,'bgt','b4'),(0x3e,'ble','b4'),(0x3f,'blt','b4'),(0x40,'bne.un','b4'),(0x41,'bge.un','b4'),(0x42,'bgt.un','b4'),
 (0x43,'ble.un','b4'),(0x44,'blt.un','b4'),(0x45,'switch','sw'),(0x46,'ldind.i1',''),(0x47,'ldind.u1',''),(0x48,'ldind.i2',''),
 (0x49,'ldind.u2',''),(0x4a,'ldind.i4',''),(0x4b,'ldind.u4',''),(0x4c,'ldind.i8',''),(0x4d,'ldind.i',''),(0x4e,'ldind.r4',''),
 (0x4f,'ldind.r8',''),(0x50,'ldind.ref',''),(0x51,'stind.ref',''),(0x52,'stind.i1',''),(0x53,'stind.i2',''),(0x54,'stind.i4',''),
 (0x55,'stind.i8',''),(0x56,'stind.r4',''),(0x57,'stind.r8',''),(0x58,'add',''),(0x59,'sub',''),(0x5a,'mul',''),(0x5b,'div',''),
 (0x5c,'div.un',''),(0x5d,'rem',''),(0x5e,'rem.un',''),(0x5f,'and',''),(0x60,'or',''),(0x61,'xor',''),(0x62,'shl',''),(0x63,'shr',''),
 (0x64,'shr.un',''),(0x65,'neg',''),(0x66,'not',''),(0x67,'conv.i1',''),(0x68,'conv.i2',''),(0x69,'conv.i4',''),(0x6a,'conv.i8',''),
 (0x6b,'conv.r4',''),(0x6c,'conv.r8',''),(0x6d,'conv.u4',''),(0x6e,'conv.u8',''),(0x6f,'callvirt','tok'),(0x70,'cpobj','tok'),
 (0x71,'ldobj','tok'),(0x72,'ldstr','tok'),(0x73,'newobj','tok'),(0x74,'castclass','tok'),(0x75,'isinst','tok'),(0x76,'conv.r.un',''),
 (0x79,'unbox','tok'),(0x7a,'throw',''),(0x7b,'ldfld','tok'),(0x7c,'ldflda','tok'),(0x7d,'stfld','tok'),(0x7e,'ldsfld','tok'),
 (0x7f,'ldsflda','tok'),(0x80,'stsfld','tok'),(0x81,'stobj','tok'),(0x82,'conv.ovf.i1.un',''),(0x83,'conv.ovf.i2.un',''),
 (0x84,'conv.ovf.i4.un',''),(0x85,'conv.ovf.i8.un',''),(0x86,'conv.ovf.u1.un',''),(0x87,'conv.ovf.u2.un',''),(0x88,'conv.ovf.u4.un',''),
 (0x89,'conv.ovf.u8.un',''),(0x8a,'conv.ovf.i.un',''),(0x8b,'conv.ovf.u.un',''),(0x8c,'box','tok'),(0x8d,'newarr','tok'),(0x8e,'ldlen',''),
 (0x8f,'ldelema','tok'),(0x90,'ldelem.i1',''),(0x91,'ldelem.u1',''),(0x92,'ldelem.i2',''),(0x93,'ldelem.u2',''),(0x94,'ldelem.i4',''),
 (0x95,'ldelem.u4',''),(0x96,'ldelem.i8',''),(0x97,'ldelem.i',''),(0x98,'ldelem.r4',''),(0x99,'ldelem.r8',''),(0x9a,'ldelem.ref',''),
 (0x9b,'stelem.i',''),(0x9c,'stelem.i1',''),(0x9d,'stelem.i2',''),(0x9e,'stelem.i4',''),(0x9f,'stelem.i8',''),(0xa0,'stelem.r4',''),
 (0xa1,'stelem.r8',''),(0xa2,'stelem.ref',''),(0xa3,'ldelem','tok'),(0xa4,'stelem','tok'),(0xa5,'unbox.any','tok'),
 (0xb3,'conv.ovf.i1',''),(0xb4,'conv.ovf.u1',''),(0xb5,'conv.ovf.i2',''),(0xb6,'conv.ovf.u2',''),(0xb7,'conv.ovf.i4',''),(0xb8,'conv.ovf.u4',''),
 (0xb9,'conv.ovf.i8',''),(0xba,'conv.ovf.u8',''),(0xc2,'refanyval','tok'),(0xc3,'ckfinite',''),(0xc6,'mkrefany','tok'),(0xd0,'ldtoken','tok'),
 (0xd1,'conv.u2',''),(0xd2,'conv.u1',''),(0xd3,'conv.i',''),(0xd4,'conv.ovf.i',''),(0xd5,'conv.ovf.u',''),(0xd6,'add.ovf',''),
 (0xd7,'add.ovf.un',''),(0xd8,'mul.ovf',''),(0xd9,'mul.ovf.un',''),(0xda,'sub.ovf',''),(0xdb,'sub.ovf.un',''),(0xdc,'endfinally',''),
 (0xdd,'leave','b4'),(0xde,'leave.s','b1'),(0xdf,'stind.i',''),(0xe0,'conv.u',''),
 (0xfe00,'arglist',''),(0xfe01,'ceq',''),(0xfe02,'cgt',''),(0xfe03,'cgt.un',''),(0xfe04,'clt',''),(0xfe05,'clt.un',''),
 (0xfe06,'ldftn','tok'),(0xfe07,'ldvirtftn','tok'),(0xfe09,'ldarg','u2'),(0xfe0a,'ldarga','u2'),(0xfe0b,'starg','u2'),(0xfe0c,'ldloc','u2'),
 (0xfe0d,'ldloca','u2'),(0xfe0e,'stloc','u2'),(0xfe0f,'localloc',''),(0xfe11,'endfilter',''),(0xfe12,'unaligned.','u1'),(0xfe13,'volatile.',''),
 (0xfe14,'tail.',''),(0xfe15,'initobj','tok'),(0xfe16,'constrained.','tok'),(0xfe17,'cpblk',''),(0xfe18,'initblk',''),(0xfe19,'no.','u1'),
 (0xfe1a,'rethrow',''),(0xfe1c,'sizeof','tok'),(0xfe1d,'refanytype',''),(0xfe1e,'readonly.',''),
]: _o(c, n, a)

def disasm(md, mi):
    row = md.tables[6][mi - 1]
    r = row[0]
    if r == 0: return ['  <no body>']
    d = md.data; o = md.rva(r)
    h = d[o]
    if h & 3 == 2:
        size = h >> 2; o += 1
    else:
        size = struct.unpack_from('<I', d, o + 4)[0]; o += (struct.unpack_from('<H', d, o)[0] >> 12) * 4
    out = []; p = o; end = o + size
    while p < end:
        off = p - o
        b = d[p]; p += 1
        if b == 0xfe:
            b2 = d[p]; p += 1; name, arg = OP2.get(b2, ('?fe%02x' % b2, ''))
        else:
            name, arg = OP1.get(b, ('?%02x' % b, ''))
        s = ''
        if arg == 'u1': s = str(d[p]); p += 1
        elif arg == 'i1': s = str(struct.unpack_from('<b', d, p)[0]); p += 1
        elif arg == 'u2': s = str(struct.unpack_from('<H', d, p)[0]); p += 2
        elif arg == 'i4': s = str(struct.unpack_from('<i', d, p)[0]); p += 4
        elif arg == 'i8': s = str(struct.unpack_from('<q', d, p)[0]); p += 8
        elif arg == 'r4': s = repr(struct.unpack_from('<f', d, p)[0]); p += 4
        elif arg == 'r8': s = repr(struct.unpack_from('<d', d, p)[0]); p += 8
        elif arg == 'b1': s = 'IL_%04x' % (p + 1 - o + struct.unpack_from('<b', d, p)[0]); p += 1
        elif arg == 'b4': s = 'IL_%04x' % (p + 4 - o + struct.unpack_from('<i', d, p)[0]); p += 4
        elif arg == 'tok': s = md.tok(struct.unpack_from('<I', d, p)[0]); p += 4
        elif arg == 'sw':
            n = struct.unpack_from('<I', d, p)[0]; p += 4
            base = p + 4 * n - o
            s = ','.join('IL_%04x' % (base + struct.unpack_from('<i', d, p + 4 * k)[0]) for k in range(n)); p += 4 * n
        out.append('  IL_%04x: %s %s' % (off, name, s))
    return out

def find(md, pat):
    rx = re.compile(pat)
    res = []
    for mi, row in enumerate(md.tables[6], 1):
        full = md.tdname(md.mowner[mi]) + '::' + row[3]
        if rx.search(full): res.append((mi, full))
    return res

if __name__ == '__main__':
    path = sys.argv[1]
    
    md = MD(path)
    mode = sys.argv[2]
    if mode == 'find':
        for mi, f in find(md, sys.argv[3]): print(mi, f)
    elif mode == 'dis':
        for mi, f in find(md, sys.argv[3]):
            print('==== %s' % f)
            print('\n'.join(disasm(md, mi)))
    elif mode == 'refs':
        # methods whose IL references a token string matching pattern
        rx = re.compile(sys.argv[3])
        for mi, row in enumerate(md.tables[6], 1):
            try: lines = disasm(md, mi)
            except Exception: continue
            hits = [l for l in lines if rx.search(l)]
            if hits:
                print('==== ' + md.tdname(md.mowner[mi]) + '::' + row[3])
                for l in hits[:6]: print(l)

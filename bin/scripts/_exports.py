import struct, sys

def load_exports(path):
    data = open(path, 'rb').read()
    e_lfanew = struct.unpack_from('<I', data, 0x3C)[0]
    assert data[e_lfanew:e_lfanew+4] == b'PE\0\0'
    coff = e_lfanew + 4
    nsec = struct.unpack_from('<H', data, coff + 2)[0]
    optsize = struct.unpack_from('<H', data, coff + 16)[0]
    opt = coff + 20
    magic = struct.unpack_from('<H', data, opt)[0]
    ddoff = opt + (96 if magic == 0x10b else 112)
    exp_rva, exp_size = struct.unpack_from('<II', data, ddoff)
    secoff = opt + optsize
    secs = []
    for i in range(nsec):
        base = secoff + i * 40
        name = data[base:base+8].rstrip(b'\0').decode('latin1')
        vsize, va, rawsize, rawptr = struct.unpack_from('<IIII', data, base + 8)
        secs.append((name, va, vsize, rawptr, rawsize))
    def rva2off(rva):
        for name, va, vsize, rawptr, rawsize in secs:
            if va <= rva < va + max(vsize, rawsize):
                return rva - va + rawptr
        return None
    off = rva2off(exp_rva)
    (_ch, _ts, _mj, _mn, _nmrva, _base, _nfns, nnames, addrfns, addrnames, addrord) = struct.unpack_from('<IIHHIIIIIII', data, off)
    out = []
    for i in range(nnames):
        nrva = struct.unpack_from('<I', data, rva2off(addrnames) + i * 4)[0]
        noff = rva2off(nrva)
        end = data.index(b'\0', noff)
        nm = data[noff:end].decode('latin1')
        ordi = struct.unpack_from('<H', data, rva2off(addrord) + i * 2)[0]
        frva = struct.unpack_from('<I', data, rva2off(addrfns) + ordi * 4)[0]
        out.append((frva, nm))
    out.sort()
    return out

path = sys.argv[1]
targets = [int(x, 16) for x in sys.argv[2:]]
exports = load_exports(path)
print("exported functions: %d" % len(exports))
for t in targets:
    best = None
    for rva, nm in exports:
        if rva <= t:
            best = (rva, nm)
        else:
            break
    if best:
        print("  offset 0x%06X  ->  %s +0x%X" % (t, best[1], t - best[0]))
    else:
        print("  offset 0x%06X  ->  before first export" % t)

import struct, sys, io, json

def read_sol(path):
    d = open(path, 'rb').read()
    if d[:4] != b'\x00\xbf\x00\x00':
        raise ValueError('not a SOL file')
    pos = 16  # 00BF + len(4) + "TCSO"(4) + 6 bytes
    # AMF0
    def amf(p):
        t = d[p]; p += 1
        if t == 0x00:  # number
            v = struct.unpack('>d', d[p:p+8])[0]; return v, p+8
        if t == 0x01:  # bool
            return bool(d[p]), p+1
        if t == 0x02:  # string
            n = struct.unpack('>H', d[p:p+2])[0]; p += 2
            return d[p:p+n].decode('utf-8', 'replace'), p+n
        if t == 0x03:  # object
            obj = {}
            while True:
                nt = d[p]; p += 1
                if nt == 0x00 and d[p] == 0x00 and d[p+1] == 0x09:
                    p += 3; return obj, p
                if nt != 0x02: break
                n = struct.unpack('>H', d[p:p+2])[0]; p += 2
                key = d[p:p+n].decode('utf-8','replace'); p += n
                val, p = amf(p)
                obj[key] = val
            return obj, p
        if t == 0x05:  # null
            return None, p
        if t == 0x06:  # undefined
            return '<undefined>', p
        if t == 0x07:  # reference
            return '<ref %d>' % struct.unpack('>H', d[p:p+2])[0], p+2
        if t == 0x08:  # ECMA array
            n = struct.unpack('>I', d[p:p+4])[0]; p += 4
            obj = {}
            while True:
                nt = d[p]; p += 1
                if nt == 0x00 and d[p] == 0x00 and d[p+1] == 0x09:
                    p += 3; return obj, p
                if nt != 0x02: break
                ln = struct.unpack('>H', d[p:p+2])[0]; p += 2
                key = d[p:p+ln].decode('utf-8','replace'); p += ln
                val, p = amf(p)
                obj[key] = val
            return obj, p
        if t == 0x0A:  # strict array
            n = struct.unpack('>I', d[p:p+4])[0]; p += 4
            arr = []
            for _ in range(n):
                v, p = amf(p)
                arr.append(v)
            return arr, p
        if t == 0x0B:  # date
            v = struct.unpack('>d', d[p:p+8])[0]
            return '<date %f>' % v, p+10
        if t == 0x0C:  # long string
            n = struct.unpack('>I', d[p:p+4])[0]; p += 4
            return d[p:p+n].decode('utf-8','replace'), p+n
        raise ValueError('unhandled AMF type 0x%02x at %d' % (t, p-1))
    # top-level: name then value
    name, pos = amf(pos)
    value, pos = amf(pos)
    return name, value

if __name__ == '__main__':
    for p in sys.argv[1:]:
        try:
            n, v = read_sol(p)
            print('=== %s  (root=%s)' % (p, n))
            print(json.dumps(v, ensure_ascii=False, indent=2, default=str))
        except Exception as e:
            print('=== %s  ERROR: %s' % (p, e))

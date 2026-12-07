#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""SOL / AMF3 只读解析器 —— 步骤 A-P1 工具
用途：读取 Flash SharedObject，打印键值树，用于判断本机是否有背包药水缓存。
只读，不写任何 .sol。
用法： python amf3dump.py <文件.sol> [更多.sol] [--maxdepth N]
"""
import sys, os, struct, json

class R:
    def __init__(self, b):
        self.b = b; self.i = 0
        self.strref = []; self.objref = []; self.traitsref = []
    def u8(self):
        v = self.b[self.i]; self.i += 1; return v
    def peek(self):
        return self.b[self.i]
    def u29(self):
        v = 0
        for _ in range(3):
            c = self.u8()
            v = (v << 7) | (c & 0x7F)
            if not (c & 0x80):
                return v
        c = self.u8()
        return (v << 8) | c
    def dbl(self):
        v = struct.unpack_from('>d', self.b, self.i)[0]; self.i += 8; return v
    def utf8v(self):
        n = self.u29()
        s = self.b[self.i:self.i + n].decode('utf-8', 'replace'); self.i += n
        return s
    def string(self):
        h = self.u29()
        if h & 1 == 0:
            idx = h >> 1
            return self.strref[idx] if idx < len(self.strref) else '<strref%d>' % idx
        n = h >> 1
        if n == 0:
            s = ''
        else:
            s = self.b[self.i:self.i + n].decode('utf-8', 'replace'); self.i += n
        self.strref.append(s)
        return s

def val(r, depth, maxdepth):
    if depth > maxdepth:
        return '<depth-limit>'
    t = r.u8()
    if t == 0x00: return '<undefined>'
    if t == 0x01: return None
    if t == 0x02: return False
    if t == 0x03: return True
    if t == 0x04: return r.u29()          # integer (U29 signed-ish, keep raw)
    if t == 0x05: return r.dbl()
    if t == 0x06: return r.string()
    if t == 0x07:                          # XMLDoc
        h = r.u29()
        if h & 1 == 0: return '<xmlref>'
        return '<xmldoc>'
    if t == 0x08:                          # Date
        h = r.u29(); r.dbl(); return '<date>'
    if t == 0x09:                          # Array
        h = r.u29()
        if h & 1 == 0:
            return '<arrref>'
        n = h >> 1
        dense = [val(r, depth + 1, maxdepth) for _ in range(n)]
        assoc = {}
        while True:
            k = r.string()
            if k == '':
                break
            assoc[k] = val(r, depth + 1, maxdepth)
        if assoc and dense:
            return {'__dense': dense, '__assoc': assoc}
        return assoc if assoc else dense
    if t == 0x0A:                          # Object
        h = r.u29()
        if h & 1 == 0:
            idx = h >> 1
            return r.objref[idx] if idx < len(r.objref) else '<objref%d>' % idx
        if h & 2 == 0:
            traits = r.traitsref[h >> 2]
        else:
            if h & 4:
                ext = r.string(); cls = None
                dyn = bool(h & 8); cnt = h >> 4
                rest = [val(r, depth + 1, maxdepth) for _ in range(cnt)]
                traits = {'externalizable': ext, 'dynamic': dyn, 'sealed': rest}
            else:
                cls = r.string(); dyn = bool(h & 8); cnt = h >> 4
                sealed_names = [r.string() for _ in range(cnt)]
                traits = {'class': cls, 'dynamic': dyn, 'sealed': sealed_names}
            r.traitsref.append(traits)
        obj = {}
        if 'class' in traits: obj['__class'] = traits['class']
        if 'externalizable' in traits: obj['__externalizable'] = traits['externalizable']
        if 'sealed' in traits and traits['sealed']:
            vals = []
            if 'sealed' in traits:
                vals = [val(r, depth + 1, maxdepth) for _ in traits['sealed']]
                if traits.get('externalizable') == '' or True:
                    pass
            if isinstance(traits['sealed'], list) and traits['sealed'] and isinstance(traits['sealed'][0], str):
                for k, v in zip(traits['sealed'], vals):
                    obj[k] = v
        if traits.get('dynamic'):
            while True:
                k = r.string()
                if k == '':
                    break
                obj[k] = val(r, depth + 1, maxdepth)
        r.objref.append(obj)
        return obj
    if t == 0x0B:                          # XML
        h = r.u29()
        if h & 1 == 0: return '<xmlref>'
        n = h >> 1; r.i += n; return '<xml>'
    if t == 0x0C:                          # ByteArray
        h = r.u29()
        if h & 1 == 0: return '<barref>'
        n = h >> 1
        data = r.b[r.i:r.i + n]; r.i += n
        return '<bytearray %d bytes: %s>' % (n, data[:32].hex())
    return '<type0x%02X>' % t

def parse_sol(path, maxdepth=8):
    b = open(path, 'rb').read()
    if len(b) < 8 or b[0] != 0x00 or b[1] != 0xBF:
        raise ValueError('不是 SOL 文件（magic 不符）')
    pos = 2
    nlen = struct.unpack_from('>H', b, pos)[0]; pos += 2
    name = b[pos:pos + nlen].decode('utf-8', 'replace'); pos += nlen
    dlen = struct.unpack_from('>I', b, pos)[0]; pos += 4
    data = b[pos:pos + dlen]
    r = R(data)
    return name, [val(r, 0, maxdepth) for _ in range(64) if r.i < len(data)]

def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    maxdepth = 8
    for a in sys.argv[1:]:
        if a.startswith('--maxdepth'):
            maxdepth = int(a.split('=')[-1])
    for p in args:
        print('=' * 70)
        print(p)
        try:
            name, vals = parse_sol(p, maxdepth)
            print('SOL 名: %r   条目数: %d' % (name, len(vals)))
            print(json.dumps(vals, ensure_ascii=False, indent=1, default=str)[:6000])
        except Exception as e:
            print('解析失败: %r' % (e,))

if __name__ == '__main__':
    main()

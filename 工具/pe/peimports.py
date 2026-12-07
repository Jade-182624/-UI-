#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""PE 导入表 / 导出表 只读扫描 —— 步骤 A 可行性判定工具
用途：
  1) 列出某个 PE（DLL/EXE）导入了哪些 DLL 的哪些函数，判断能否做 IAT hook。
  2) 判断目标是否是 COM 服务器（有无 DllGetClassObject）。
只读，不加载不执行目标文件。
用法： python peimports.py <文件> [--filter 关键字]
"""
import sys, struct

class PE:
    def __init__(self, path):
        self.d = open(path, 'rb').read()
        d = self.d
        if d[:2] != b'MZ':
            raise ValueError('不是 PE 文件')
        self.e_lfanew = struct.unpack_from('<I', d, 0x3C)[0]
        if d[self.e_lfanew:self.e_lfanew + 4] != b'PE\0\0':
            raise ValueError('PE 签名不符')
        fh = self.e_lfanew + 4
        self.machine = struct.unpack_from('<H', d, fh)[0]
        self.nsec = struct.unpack_from('<H', d, fh + 2)[0]
        self.opt_size = struct.unpack_from('<H', d, fh + 16)[0]
        self.magic = struct.unpack_from('<H', d, fh + 20)[0]
        self.opt = fh + 20
        self.is64 = self.magic == 0x20b
        self.image_base = struct.unpack_from('<Q' if self.is64 else '<I', d, self.opt + 24 if not self.is64 else self.opt + 24)[0]
        dd = self.opt + (112 if self.is64 else 96)
        self.dd = [struct.unpack_from('<II', d, dd + 8 * i) for i in range(16)]
        self.sec = []
        sh = self.opt + self.opt_size
        for i in range(self.nsec):
            o = sh + 40 * i
            name = d[o:o + 8].rstrip(b'\0').decode('ascii', 'replace')
            vsize, vaddr, rawsize, rawpos = struct.unpack_from('<IIII', d, o + 8)
            self.sec.append((name, vaddr, vsize, rawpos, rawsize))

    def arch(self):
        return {0x14c: 'x86 (32 位)', 0x8664: 'x64 (64 位)', 0xaa64: 'ARM64'}.get(self.machine, hex(self.machine))

    def rva2off(self, rva):
        for name, vaddr, vsize, rawpos, rawsize in self.sec:
            if vaddr <= rva < vaddr + max(vsize, rawsize):
                return rawpos + (rva - vaddr)
        return None

    def cstr(self, off, maxlen=256):
        if off is None:
            return ''
        end = self.d.find(b'\0', off, off + maxlen)
        return self.d[off:end].decode('ascii', 'replace') if end > 0 else ''

    def imports(self):
        rva, size = self.dd[1]
        out = {}
        if not rva:
            return out
        off = self.rva2off(rva)
        if off is None:
            return out
        thunk_size = 8 if self.is64 else 4
        while True:
            oft, tds, fc, name_rva, ft = struct.unpack_from('<IIIII', self.d, off)
            if not name_rva:
                break
            dll = self.cstr(self.rva2off(name_rva))
            funcs = []
            walk = self.rva2off(oft) if oft else self.rva2off(ft)
            if walk is not None:
                for i in range(20000):
                    val = struct.unpack_from('<Q' if self.is64 else '<I', self.d, walk + i * thunk_size)[0]
                    if val == 0:
                        break
                    if self.is64 and (val >> 63):
                        funcs.append('#ord%d' % (val & 0xFFFF))
                    elif (not self.is64) and (val >> 31):
                        funcs.append('#ord%d' % (val & 0xFFFF))
                    else:
                        funcs.append(self.cstr(self.rva2off(val & 0x7FFFFFFF) + 2))
            out[dll] = funcs
            off += 20
        return out

    def exports(self):
        rva, size = self.dd[0]
        if not rva:
            return []
        off = self.rva2off(rva)
        if off is None:
            return []
        (_, _, _, _, _, nnames, addr_names) = struct.unpack_from('<IIHHIIII', self.d, off)[:7], None, None
        vals = struct.unpack_from('<IIHHIIIIIII', self.d, off)
        nnames = vals[6]
        addr_names = vals[8]
        names = []
        an = self.rva2off(addr_names)
        for i in range(min(nnames, 4096)):
            nr = struct.unpack_from('<I', self.d, an + 4 * i)[0]
            names.append(self.cstr(self.rva2off(nr)))
        return names


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    flt = None
    for a in sys.argv[1:]:
        if a.startswith('--filter'):
            flt = a.split('=', 1)[-1]
    for p in args:
        print('=' * 72)
        print(p)
        try:
            pe = PE(p)
            print('架构: %s   节数: %d   ImageBase: 0x%X' % (pe.arch(), pe.nsec, pe.image_base))
            ex = pe.exports()
            print('导出函数数: %d' % len(ex))
            key = [e for e in ex if e in ('DllGetClassObject', 'DllCanUnloadNow', 'DllRegisterServer', 'DllInstall')]
            if key:
                print('  COM 服务器标志: %s' % ', '.join(key))
            imps = pe.imports()
            print('导入 DLL 数: %d' % len(imps))
            for dll, fs in sorted(imps.items()):
                if flt and flt.lower() not in dll.lower() and not any(flt.lower() in f.lower() for f in fs):
                    continue
                print('  [%s] %d 个' % (dll, len(fs)))
                if flt:
                    for f in fs:
                        if flt.lower() in f.lower() or flt.lower() in dll.lower():
                            print('      %s' % f)
        except Exception as e:
            print('解析失败: %r' % (e,))


if __name__ == '__main__':
    main()

#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""SWF 标签分析 / ABC 注入工具（自研）
用途：
  info  <swf>            列出标签结构与已用字符 ID
  abc   <swf> <out>      提取 DoABC2 的 ABC 负载
  inject <swf> <abc> <out> [--tagid N] [--name S] [--target SIZE]
                         把 ABC 作为新字符注入，并补零到 target 大小
只读源文件，输出另存。
"""
import sys, zlib, struct, os

DEF_WITH_ID = {2, 6, 7, 10, 11, 13, 14, 17, 18, 19, 20, 21, 22, 32, 33, 34, 35,
               36, 37, 39, 46, 48, 60, 62, 73, 75, 78, 83, 84, 87, 88}


def read_swf(path):
    d = open(path, 'rb').read()
    sig = d[:3]
    if sig not in (b'CWS', b'FWS', b'ZWS'):
        raise ValueError('不是 SWF')
    declared = struct.unpack_from('<I', d, 4)[0]
    if sig == b'FWS':
        body = d[8:]
    elif sig == b'CWS':
        body = zlib.decompress(d[8:])
    else:
        raise ValueError('LZMA 压缩的 SWF 未支持')
    return sig, declared, body


def rect_len(body):
    return (5 + ((body[0] >> 3) & 0x1F) * 4 + 7) // 8


def walk(body, start, end, depth, out, collect_ids):
    """遍历标签，记录 (code, size, payload_off, tag_start)；递归进入 DefineSprite"""
    cur = start
    while cur + 2 <= end:
        tag_start = cur
        h = struct.unpack_from('<H', body, cur)[0]
        cur += 2
        code = h >> 6
        size = h & 0x3F
        if size == 0x3F:
            size = struct.unpack_from('<I', body, cur)[0]
            cur += 4
        payload = cur
        if payload + size > end:
            out.append((code, size, payload, tag_start, depth, 'TRUNCATED'))
            return
        out.append((code, size, payload, tag_start, depth, ''))
        if code == 39 and size >= 4:  # DefineSprite
            sid = struct.unpack_from('<H', body, payload)[0]
            if collect_ids is not None:
                collect_ids.add(sid)
            frames = struct.unpack_from('<H', body, payload + 2)[0]
            walk(body, payload + 4, payload + size, depth + 1, out, collect_ids)
        elif code in DEF_WITH_ID and size >= 2:
            if collect_ids is not None:
                collect_ids.add(struct.unpack_from('<H', body, payload)[0])
        cur += size
        if code == 0:
            return


def do_info(path):
    sig, declared, body = read_swf(path)
    ids = set()
    tags = []
    rl = rect_len(body)
    walk(body, rl + 4, len(body), 0, tags, ids)
    print('文件: %s' % path)
    print('签名: %s  声明长度: %d  实际解压: %d' % (sig.decode(), declared, len(body)))
    print('标签数: %d  已用字符 ID 数: %d  最大 ID: %s' % (len(tags), len(ids), max(ids) if ids else '-'))
    print('\n%-4s %-6s %-8s %-8s %s' % ('深', 'code', 'size', 'offset', '说明'))
    names = {0: 'End', 1: 'ShowFrame', 69: 'FileAttributes', 77: 'Metadata',
             65: 'ScriptLimits', 82: 'DoABC2', 76: 'SymbolClass', 39: 'DefineSprite',
             26: 'PlaceObject2', 9: 'SetBackgroundColor', 43: 'FrameLabel'}
    for code, size, payload, ts, depth, note in tags[:60]:
        print('%-4d %-6d %-8d %-8d %s %s' % (depth, code, size, ts, names.get(code, ''), note))
    if len(tags) > 60:
        print('... 其余 %d 个标签省略' % (len(tags) - 60))
    show = [t for t in tags if t[0] in (1, 82, 76, 77, 69, 65)]
    print('\n关键标签:')
    for code, size, payload, ts, depth, note in show[:20]:
        print('  code=%-3d size=%-7d off=%-7d %s' % (code, size, ts, names.get(code, '')))
    if ids:
        gaps = [i for i in range(1, 400) if i not in ids]
        print('\n建议可用 ID（前 10 个空档 >= 1000）: %s' % [i for i in gaps if i >= 1000][:10])
    return body, tags, ids


def tag(code, payload):
    if len(payload) < 0x3F:
        return struct.pack('<H', (code << 6) | len(payload)) + payload
    return struct.pack('<HI', (code << 6) | 0x3F, len(payload)) + payload


def build_inject_tags(body, abc_bytes, new_id, class_name, abc_name, with_symbol=True):
    """构造 DoABC2 + DefineSprite + PlaceObject2 (+ SymbolClass)"""
    out = b''
    # DoABC2: flags(u32=0) + name(u8z) + abc
    abc_tag = struct.pack('<I', 0) + abc_name.encode('utf-8') + b'\0' + abc_bytes
    out += tag(82, abc_tag)
    # DefineSprite(new_id): id(u16) + frameCount(u16) + ShowFrame + End
    sprite = struct.pack('<HH', new_id, 1) + tag(1, b'') + tag(0, b'')
    out += tag(39, sprite)
    # PlaceObject2: flags=0x02(HasCharacter) + depth(u16) + characterId(u16)
    place = bytes([0x02]) + struct.pack('<HH', 1000, new_id)
    out += tag(26, place)
    # SymbolClass: count=1 + (new_id, name)；合并模式下由调用方改写原标签，这里不再另起一个
    if with_symbol:
        sc = struct.pack('<H', 1) + struct.pack('<H', new_id) + class_name.encode('utf-8') + b'\0'
        out += tag(76, sc)
    return out


def to_zws(newbody, version=13):
    """把 SWF 本体压成 ZWS(LZMA)。SWF 支持 LZMA，压缩率优于 deflate，可换取配额空间。"""
    import lzma
    filt = [{"id": lzma.FILTER_LZMA1, "dict_size": 1 << 22, "lc": 3, "lp": 0, "pb": 2}]
    props = lzma._encode_filter_properties(filt[0])
    comp = lzma.compress(newbody, format=lzma.FORMAT_RAW, filters=filt)
    return b'ZWS' + bytes([version]) + struct.pack('<I', len(newbody) + 8) + props + struct.pack('<Q', len(newbody)) + comp


def do_inject(src, abcf, dst, tagid=16001, cls='easy.Probe', abcname='EasyPotion.probe', target=245463, drop_meta=False, zopfli_iter=0, merge_sc=True, use_zws=False, drop_tags=None, shrink_binary=False):
    sig, declared, body = read_swf(src)
    abc = open(abcf, 'rb').read()
    tags = []
    ids = set()
    rl = rect_len(body)
    walk(body, rl + 4, len(body), 0, tags, ids)
    if tagid in ids:
        raise ValueError('ID %d 已被占用' % tagid)
    # 插入点：优先插到已有 SymbolClass 之前（这样我们的 ABC 在引用它的 SymbolClass 之前定义）
    sym = None
    for code, size, payload, ts, depth, note in tags:
        if code == 76 and depth == 0:
            sym = (size, payload, ts)
            break

    ins = None
    for code, size, payload, ts, depth, note in tags:
        if code == 1 and depth == 0:
            ins = ts
            break
    if ins is None:
        raise ValueError('找不到根层 ShowFrame')

    merged_sc = None
    if merge_sc and sym is not None:
        size, payload, ts = sym
        cnt = struct.unpack_from('<H', body, payload)[0]
        q = payload + 2
        items = []
        for i in range(cnt):
            tid = struct.unpack_from('<H', body, q)[0]; q += 2
            e = body.index(0, q)
            nm = body[q:e].decode('utf-8', 'replace'); q = e + 1
            items.append((tid, nm))
        if not any(t == tagid for t, n in items):
            items.append((tagid, cls))
            raw = struct.pack('<H', len(items))
            for tid, nm in items:
                raw += struct.pack('<H', tid) + nm.encode('utf-8') + b'\0'
            merged_sc = (ts, payload + size, tag(76, raw))
            ins = ts           # 我们的 ABC 插到 SymbolClass 之前
            print('合并 SymbolClass：原 %d 项 -> %d 项' % (cnt, len(items)))

    drop = set(drop_tags or ())
    if drop_meta: drop.add(77)
    if drop:
        keep = body[:rl + 4]
        cur = rl + 4
        while cur < ins:
            h = struct.unpack_from('<H', body, cur)[0]
            c = h >> 6; sz = h & 0x3F; ln = 2
            if sz == 0x3F:
                sz = struct.unpack_from('<I', body, cur + 2)[0]; ln = 6
            if c not in drop:
                keep += body[cur:cur + ln + sz]
            cur += ln + sz
        head = keep
    else:
        head = body[:ins]
    tail = body[ins:]
    if shrink_binary:
        # 把内嵌的加载 Logo SWF 换成一个最小的合法空 SWF：它在整体压缩中不可再压，
        # 而新增的 AS3 代码需要配额，只能从这里腾。
        rebuilt = b''
        cur2 = rl + 4
        while cur2 < ins:
            h2 = struct.unpack_from('<H', body, cur2)[0]
            c2 = h2 >> 6; s2 = h2 & 0x3F; l2 = 2
            if s2 == 0x3F:
                s2 = struct.unpack_from('<I', body, cur2 + 2)[0]; l2 = 6
            if c2 == 87:
                payload2 = body[cur2 + l2:cur2 + l2 + s2]
                tid2 = struct.unpack_from('<H', payload2, 0)[0]
                tiny = b'FWS' + bytes([9]) + struct.pack('<I', 9)  # 头 8 字节
                tiny += b'\x00\x00'                                  # End 标签
                newpay = struct.pack('<H', tid2) + bytes(4) + tiny
                rebuilt += tag(87, newpay)
                print('已把内嵌 SWF(tag %d) 从 %d 字节缩到 %d 字节' % (tid2, s2, len(newpay)))
            else:
                rebuilt += body[cur2:cur2 + l2 + s2]
            cur2 += l2 + s2
        head = rebuilt

    inject = build_inject_tags(body, abc, tagid, cls, abcname, with_symbol=(merged_sc is None))
    if merged_sc is None:
        newbody = head + inject + tail
    else:
        sc_start, sc_end, sc_tag = merged_sc
        # head 已经截到 SymbolClass 起点，先放我们的 ABC 组，再放合并后的 SymbolClass
        newbody = head + inject + sc_tag + body[sc_end:]
    ver = open(src, 'rb').read()[3]
    # 重新压缩：签名保持 CWS，声明长度 = 新解压长度
    if use_zws:
        ver = open(src, 'rb').read()[3]
        swf = to_zws(newbody, ver)
        print('使用 ZWS(LZMA)')
    elif zopfli_iter > 0:
        import zopfli.zlib as _zz
        comp = _zz.compress(newbody, numiterations=zopfli_iter)
        print('使用 zopfli（iter=%d）' % zopfli_iter)
    else:
        comp = zlib.compress(newbody, 9)
    if not use_zws:
        swf = b'CWS' + bytes([ver]) + struct.pack('<I', len(newbody) + 8) + comp
    if target:
        if len(swf) > target:
            print('警告: 压缩后 %d 字节 > 目标 %d，超出 %d（需要更强压缩或减标签）' % (len(swf), target, len(swf) - target))
        else:
            pad = target - len(swf)
            swf = swf + b'\0' * pad
            print('补零 %d 字节 -> 共 %d 字节' % (pad, len(swf)))
    open(dst, 'wb').write(swf)
    print('原始 %d -> 新 %d 字节（解压 %d）；插入处 offset=%d, ID=%d, 类=%s' % (
        os.path.getsize(src), len(swf), len(newbody), ins, tagid, cls))
    return len(swf), len(newbody)


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return
    cmd = sys.argv[1]
    if cmd == 'info':
        do_info(sys.argv[2])
    elif cmd == 'inject':
        src, abcf, dst = sys.argv[2], sys.argv[3], sys.argv[4]
        opts = {'tagid': 16001, 'cls': 'easy.Probe', 'abcname': 'EasyPotion.probe', 'target': 245463, 'drop_meta': False, 'zopfli_iter': 0, 'merge_sc': True, 'use_zws': False, 'drop_tags': None, 'shrink_binary': False}
        for a in sys.argv[5:]:
            if a.startswith('--tagid'): opts['tagid'] = int(a.split('=')[1])
            elif a.startswith('--cls'): opts['cls'] = a.split('=')[1]
            elif a.startswith('--name'): opts['abcname'] = a.split('=')[1]
            elif a.startswith('--target'): opts['target'] = int(a.split('=')[1])
            elif a.startswith('--zopfli'): opts['zopfli_iter'] = int(a.split('=')[1])
            elif a == '--drop-meta': opts['drop_meta'] = True
            elif a == '--no-merge': opts['merge_sc'] = False
            elif a == '--zws': opts['use_zws'] = True
            elif a.startswith('--drop-tags'): opts['drop_tags'] = [int(x) for x in a.split('=')[1].split(',')]
            elif a == '--shrink-binary': opts['shrink_binary'] = True
        do_inject(src, abcf, dst, **opts)
    else:
        print(__doc__)


if __name__ == '__main__':
    main()

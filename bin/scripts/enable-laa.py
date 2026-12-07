# 给 32 位 exe 打开 4GB 地址空间（IMAGE_FILE_LARGE_ADDRESS_AWARE）
# 用法：python enable-laa.py <exe> [<exe> ...]
# 背景：32 位进程默认只有 2GB 用户地址空间，跑 Flash 撑爆后就是"卡死"（不是崩溃）。
#      置位后，在 64 位 Windows 上可用到 4GB。
import struct
import sys


def enable(path):
    with open(path, 'rb') as f:
        d = bytearray(f.read())

    if d[:2] != b'MZ':
        print('%-24s 不是 PE 文件，跳过' % path)
        return False

    pe = struct.unpack('<I', bytes(d[0x3c:0x40]))[0]
    if d[pe:pe + 4] != b'PE\0\0':
        print('%-24s PE 头异常，跳过' % path)
        return False

    machine = struct.unpack('<H', bytes(d[pe + 4:pe + 6]))[0]
    if machine != 0x014c:
        print('%-24s 不是 32 位程序（machine=0x%04x），无需处理' % (path, machine))
        return False

    off = pe + 22
    chars = struct.unpack('<H', bytes(d[off:off + 2]))[0]
    if chars & 0x0020:
        print('%-24s 已经是 LARGEADDRESSAWARE' % path)
        return True

    d[off:off + 2] = struct.pack('<H', chars | 0x0020)
    with open(path, 'wb') as f:
        f.write(bytes(d))
    print('%-24s 0x%04x -> 0x%04x  已开启 4GB' % (path, chars, chars | 0x0020))
    return True


if __name__ == '__main__':
    if len(sys.argv) < 2:
        print(__doc__ or 'usage: enable-laa.py <exe> ...')
        sys.exit(2)
    ok = True
    for p in sys.argv[1:]:
        try:
            ok = enable(p) and ok
        except Exception as e:
            print('%-24s 失败: %s' % (p, e))
            ok = False
    sys.exit(0 if ok else 1)

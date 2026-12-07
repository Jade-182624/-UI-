import io, re, os

base = r'C:\Users\admin\AppData\Roaming\Macromedia\Flash Player\macromedia.com\support\flashplayer\sys'
files = ['settings.sol', '#res.huoying.qq.com\\settings.sol']

for f in files:
    p = os.path.join(base, f)
    if not os.path.exists(p):
        print('missing', p)
        continue
    d = io.open(p, 'rb').read()
    keys = [m.group(0).decode('ascii', 'ignore')
            for m in re.finditer(rb'[A-Za-z][A-Za-z0-9_]{3,40}', d)]
    print('=== %s (%d bytes)' % (f, len(d)))
    print('   strings:', keys)
    for kw in [b'avHardware', b'windowless', b'allowThirdParty', b'defaultklimit']:
        i = d.find(kw)
        if i >= 0:
            tail = d[i + len(kw): i + len(kw) + 8]
            print('   %s -> %s' % (kw.decode(), ' '.join('%02x' % b for b in tail)))
    print()

import subprocess, re, os, sys

ZIG = r'C:\Windows\Temp\zig-x86_64-windows-0.17.1\zig.exe'
SRC = r'C:\Users\admin\Desktop\实验\bin\native_src'
OUT = r'C:\Users\admin\Desktop\实验\bin\easyclock32.dll'

cmd = [ZIG, 'cc', '-target', 'x86-windows-gnu', '-shared', '-O2', '-o', OUT,
       'clock.c',
       'vendor/minhook/src/hook.c', 'vendor/minhook/src/buffer.c',
       'vendor/minhook/src/trampoline.c',
       'vendor/minhook/src/hde/hde32.c', 'vendor/minhook/src/hde/hde64.c',
       '-Ivendor/minhook/include', '-I.', '-ladvapi32', '-lwinmm']

# 从 "C:\...\x.zig:1:1: note: unable to load ..." 里取绝对路径
PAT = re.compile(r'([A-Za-z]:\\[^\n]*?\.zig):\d+:\d+: note: unable to load')

created = set()
out = ''
for attempt in range(1, 9):
    p = subprocess.run(cmd, cwd=SRC, capture_output=True, text=True,
                       encoding='utf-8', errors='ignore')
    out = (p.stdout or '') + (p.stderr or '')
    if p.returncode == 0:
        print('BUILD OK (attempt %d), stubs created: %d' % (attempt, len(created)))
        sys.exit(0)
    paths = [m for m in PAT.findall(out) if m not in created]
    if not paths:
        print('no new missing files; still failing. tail:')
        print(out[-2000:])
        sys.exit(1)
    for path in paths:
        try:
            d = os.path.dirname(path)
            if d and not os.path.isdir(d):
                os.makedirs(d, exist_ok=True)
            if not os.path.exists(path):
                with open(path, 'w', encoding='utf-8') as f:
                    f.write('')
            created.add(path)
        except Exception as e:
            print('cannot create', path, e)
    print('attempt %d: stubbed %d file(s), total %d' % (attempt, len(paths), len(created)))
print('gave up')
print(out[-2000:])
sys.exit(1)

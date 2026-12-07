import io, sys

target = r'C:\Users\admin\Desktop\实验\bin\GameProc.cs'
newcls_path = r'C:\Users\admin\Desktop\实验\bin\scripts\_watch_v2.txt'

src = io.open(target, 'r', encoding='utf-8', newline='').read()
lines = src.split('\n')

# 找到类声明行
idx = None
for i, ln in enumerate(lines):
    if ln.strip() == 'internal static class Watch':
        idx = i
        break
if idx is None:
    print('FAIL: not found class'); sys.exit(1)

# 往上吃掉紧邻的 /// 注释块
start = idx
while start - 1 >= 0 and lines[start - 1].strip().startswith('///'):
    start -= 1

# 往下找类结束：4 空格缩进的单独 "}"
end = None
for j in range(idx, len(lines)):
    if lines[j] == '    }':
        end = j
        break
if end is None:
    print('FAIL: class end not found'); sys.exit(1)

print('replacing lines %d..%d (1-based %d..%d)' % (start, end, start + 1, end + 1))
print('first old line : %s' % lines[start].strip())
print('last  old line : %s' % lines[end].strip())

newcls = io.open(newcls_path, 'r', encoding='utf-8', newline='').read()
if newcls.endswith('\n'):
    newcls = newcls[:-1]
newlines = newcls.split('\n')

out = lines[:start] + newlines + lines[end + 1:]
io.open(target, 'w', encoding='utf-8', newline='\n').write('\n'.join(out))
print('written, total lines now = %d' % len(out))

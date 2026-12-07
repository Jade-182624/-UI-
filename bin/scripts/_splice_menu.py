import io, sys

target = r'C:\Users\admin\Desktop\实验\bin\GameHost.cs'
add = r'C:\Users\admin\Desktop\实验\bin\scripts\_overflow_menu.txt'

src = io.open(target, 'r', encoding='utf-8', newline='').read()
lines = src.split('\n')

# 找到最后一个只含 "}" 的行（命名空间收尾）
last = None
for i in range(len(lines) - 1, -1, -1):
    if lines[i].rstrip('\r') == '}':
        last = i
        break
if last is None:
    print('FAIL: namespace end not found'); sys.exit(1)

cls = io.open(add, 'r', encoding='utf-8', newline='').read()
if cls.endswith('\n'):
    cls = cls[:-1]

# 保证类前有一个空行
if last - 1 >= 0 and lines[last - 1].strip() != '':
    body = [''] + cls.split('\n')
else:
    body = cls.split('\n')

out = lines[:last] + body + lines[last:]
io.open(target, 'w', encoding='utf-8', newline='\n').write('\n'.join(out))
print('inserted OverflowMenu before line %d, total lines now %d' % (last + 1, len(out)))

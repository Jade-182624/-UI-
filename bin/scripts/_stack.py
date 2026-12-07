import ctypes, ctypes.wintypes as wt, sys, time, collections

k32 = ctypes.WinDLL('kernel32', use_last_error=True)
PROCESS_VM_READ = 0x0010
PROCESS_QUERY_INFORMATION = 0x0400
THREAD_GET_CONTEXT = 0x0008
THREAD_SUSPEND_RESUME = 0x0002
TH32CS_SNAPMODULE = 0x08
TH32CS_SNAPMODULE32 = 0x10
TH32CS_SNAPTHREAD = 0x04
INVALID = ctypes.c_void_p(-1).value

class MODULEENTRY32(ctypes.Structure):
    _fields_ = [("dwSize", wt.DWORD), ("th32ModuleID", wt.DWORD), ("th32ProcessID", wt.DWORD),
                ("GlblcntUsage", wt.DWORD), ("ProccntUsage", wt.DWORD),
                ("modBaseAddr", ctypes.c_void_p), ("modBaseSize", wt.DWORD),
                ("hModule", wt.HMODULE), ("szModule", ctypes.c_char * 256),
                ("szExePath", ctypes.c_char * 260)]

class THREADENTRY32(ctypes.Structure):
    _fields_ = [("dwSize", wt.DWORD), ("cntUsage", wt.DWORD), ("th32ThreadID", wt.DWORD),
                ("th32OwnerProcessID", wt.DWORD), ("tpBasePri", ctypes.c_long),
                ("tpDeltaPri", ctypes.c_long), ("dwFlags", wt.DWORD)]

class WOW64_CONTEXT(ctypes.Structure):
    _fields_ = [("ContextFlags", wt.DWORD),
                ("Dr0", wt.DWORD), ("Dr1", wt.DWORD), ("Dr2", wt.DWORD), ("Dr3", wt.DWORD),
                ("Dr6", wt.DWORD), ("Dr7", wt.DWORD),
                ("FloatSave", ctypes.c_byte * 112),
                ("SegGs", wt.DWORD), ("SegFs", wt.DWORD), ("SegEs", wt.DWORD), ("SegDs", wt.DWORD),
                ("Edi", wt.DWORD), ("Esi", wt.DWORD), ("Ebx", wt.DWORD), ("Edx", wt.DWORD),
                ("Ecx", wt.DWORD), ("Eax", wt.DWORD),
                ("Ebp", wt.DWORD), ("Eip", wt.DWORD), ("SegCs", wt.DWORD), ("EFlags", wt.DWORD),
                ("Esp", wt.DWORD), ("SegSs", wt.DWORD),
                ("ExtendedRegisters", ctypes.c_byte * 512)]

def modules(pid):
    snap = k32.CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, pid)
    me = MODULEENTRY32(); me.dwSize = ctypes.sizeof(me)
    out = []
    ok = k32.Module32First(snap, ctypes.byref(me))
    while ok:
        out.append((me.modBaseAddr or 0, me.modBaseSize, me.szModule.decode('latin1')))
        ok = k32.Module32Next(snap, ctypes.byref(me))
    k32.CloseHandle(snap)
    return sorted(out)

def which(mods, addr):
    for base, size, name in mods:
        if base <= addr < base + size:
            return name, addr - base
    return None, 0

pid = int(sys.argv[1]); tid = int(sys.argv[2])
mods = modules(pid)
hproc = k32.OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, False, pid)

def read_mem(addr, n):
    buf = ctypes.create_string_buffer(n)
    got = ctypes.c_size_t(0)
    if k32.ReadProcessMemory(wt.HANDLE(hproc), ctypes.c_void_p(addr), buf, n, ctypes.byref(got)):
        return buf.raw[:got.value]
    return None

ht = k32.OpenThread(THREAD_GET_CONTEXT | THREAD_SUSPEND_RESUME, False, tid)
k32.SuspendThread(wt.HANDLE(ht))
ctx = WOW64_CONTEXT(); ctx.ContextFlags = 0x00010003
ok = k32.Wow64GetThreadContext(wt.HANDLE(ht), ctypes.byref(ctx))
k32.ResumeThread(wt.HANDLE(ht))

name, off = which(mods, ctx.Eip)
print("context ok=%s  Eip=%s+0x%X  Esp=0x%08X  Ebp=0x%08X" % (ok, name, off, ctx.Esp, ctx.Ebp))

# 1) EBP 链
print("=== EBP chain ===")
ebp = ctx.Ebp
seen = set()
for i in range(24):
    if ebp == 0 or ebp in seen or ebp < 0x1000:
        break
    seen.add(ebp)
    raw = read_mem(ebp, 8)
    if not raw or len(raw) < 8:
        print("  [%2d] read fail at 0x%08X" % (i, ebp)); break
    next_ebp, ret = struct_unpack = (int.from_bytes(raw[0:4], 'little'), int.from_bytes(raw[4:8], 'little'))
    mn, mo = which(mods, ret)
    print("  [%2d] ebp=0x%08X  ret=0x%08X  %s" % (i, ebp, ret, (mn + "+0x%X" % mo) if mn else "<not in module>"))
    if next_ebp <= ebp:
        break
    ebp = next_ebp

# 2) 栈扫描（ESP..ESP+2048 里所有落在模块内的地址）
print("=== stack scan (values pointing into modules) ===")
stack = read_mem(ctx.Esp, 2048)
counts = collections.Counter()
seq = []
if stack:
    for i in range(0, len(stack) - 3, 4):
        v = int.from_bytes(stack[i:i+4], 'little')
        mn, mo = which(mods, v)
        if mn:
            seq.append((i, mn, mo, v))
            counts[mn] += 1
    for i, mn, mo, v in seq[:40]:
        print("  +%04X  0x%08X  %s+0x%X" % (i, v, mn, mo))
print("=== module hit counts in stack ===")
for mn, c in counts.most_common(15):
    print("  %-22s %d" % (mn, c))

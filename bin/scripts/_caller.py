import ctypes, ctypes.wintypes as wt, sys, time, collections

k32 = ctypes.WinDLL('kernel32', use_last_error=True)
PROCESS_VM_READ = 0x0010
PROCESS_QUERY_INFORMATION = 0x0400
THREAD_GET_CONTEXT = 0x0008
THREAD_SUSPEND_RESUME = 0x0002
TH32CS_SNAPMODULE = 0x08
TH32CS_SNAPMODULE32 = 0x10
INVALID = ctypes.c_void_p(-1).value

class MODULEENTRY32(ctypes.Structure):
    _fields_ = [("dwSize", wt.DWORD), ("th32ModuleID", wt.DWORD), ("th32ProcessID", wt.DWORD),
                ("GlblcntUsage", wt.DWORD), ("ProccntUsage", wt.DWORD),
                ("modBaseAddr", ctypes.c_void_p), ("modBaseSize", wt.DWORD),
                ("hModule", wt.HMODULE), ("szModule", ctypes.c_char * 256),
                ("szExePath", ctypes.c_char * 260)]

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

def which(mods, a):
    for b, s, n in mods:
        if b <= a < b + s:
            return n, a - b
    return "<jitted/unknown>", a

pid = int(sys.argv[1]); tid = int(sys.argv[2]); n = int(sys.argv[3]) if len(sys.argv) > 3 else 200
mods = modules(pid)
hproc = k32.OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, False, pid)

def rd(addr, size=4):
    buf = ctypes.create_string_buffer(size); got = ctypes.c_size_t(0)
    if k32.ReadProcessMemory(wt.HANDLE(hproc), ctypes.c_void_p(addr), buf, size, ctypes.byref(got)):
        return buf.raw[:got.value]
    return None

ht = k32.OpenThread(THREAD_GET_CONTEXT | THREAD_SUSPEND_RESUME, False, tid)
eip_mod = collections.Counter()
ret_mod = collections.Counter()
loops = collections.Counter()
esp_hist = []
for i in range(n):
    if k32.SuspendThread(wt.HANDLE(ht)) == 0xFFFFFFFF:
        break
    ctx = WOW64_CONTEXT(); ctx.ContextFlags = 0x00010003
    ok = k32.Wow64GetThreadContext(wt.HANDLE(ht), ctypes.byref(ctx))
    k32.ResumeThread(wt.HANDLE(ht))
    if not ok:
        continue
    m, o = which(mods, ctx.Eip)
    eip_mod[(m, o)] += 1
    raw = rd(ctx.Esp + ctx.Ebp * 0)
    # 取 [Esp] 作为返回地址（调用者）
    raw = rd(ctx.Esp, 4)
    if raw:
        ret = int.from_bytes(raw, 'little')
        rm, ro = which(mods, ret)
        ret_mod[(rm, ro)] += 1
        loops[(m, o, ret)] += 1
    esp_hist.append(ctx.Esp)
    time.sleep(0.005)

print("samples = %d" % sum(eip_mod.values()))
print("=== EIP 分布 ===")
for (m, o), c in eip_mod.most_common(8):
    print("  %-24s +0x%-6X  %d" % (m, o, c))
print("=== [Esp] 返回地址分布（谁在调用它）===")
for (m, o), c in ret_mod.most_common(8):
    print("  %-24s +0x%-6X  %d" % (m, o, c))
print("=== ESP 是否稳定（同一调用点循环） ===")
print("  distinct esp = %d / %d    min=0x%08X max=0x%08X" % (len(set(esp_hist)), len(esp_hist), min(esp_hist), max(esp_hist)))
print("=== (eip, ret) 组合 top 5 ===")
for (m, o, ret), c in loops.most_common(5):
    rm, ro = which(mods, ret)
    print("  eip %s+0x%X  <- %s+0x%X   x%d" % (m, o, rm, ro, c))

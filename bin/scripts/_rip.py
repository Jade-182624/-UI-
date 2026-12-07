import ctypes, ctypes.wintypes as wt, time, sys, collections

k32 = ctypes.WinDLL('kernel32', use_last_error=True)
TH32CS_SNAPMODULE = 0x00000008
TH32CS_SNAPMODULE32 = 0x00000010
TH32CS_SNAPTHREAD = 0x00000004
INVALID = ctypes.c_void_p(-1).value
THREAD_GET_CONTEXT = 0x0008
THREAD_SUSPEND_RESUME = 0x0002
THREAD_QUERY_INFORMATION = 0x0040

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
    return out

def threads(pid):
    snap = k32.CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0)
    te = THREADENTRY32(); te.dwSize = ctypes.sizeof(te)
    ids = []
    ok = k32.Thread32First(snap, ctypes.byref(te))
    while ok:
        if te.th32OwnerProcessID == pid:
            ids.append(te.th32ThreadID)
        ok = k32.Thread32Next(snap, ctypes.byref(te))
    k32.CloseHandle(snap)
    return ids

def sample(tid, mods):
    h = k32.OpenThread(THREAD_GET_CONTEXT | THREAD_SUSPEND_RESUME | THREAD_QUERY_INFORMATION, False, tid)
    if not h:
        return None
    try:
        if k32.SuspendThread(wt.HANDLE(h)) == 0xFFFFFFFF:
            return None
        ctx = WOW64_CONTEXT()
        ctx.ContextFlags = 0x00010003  # CONTROL | INTEGER
        ok = k32.Wow64GetThreadContext(wt.HANDLE(h), ctypes.byref(ctx))
        k32.ResumeThread(wt.HANDLE(h))
        if not ok:
            return None
        eip = ctx.Eip
        for base, size, name in mods:
            if base <= eip < base + size:
                return (name, eip, eip - base, ctx.Esp)
        return ("<unknown>", eip, 0, ctx.Esp)
    finally:
        k32.CloseHandle(ctypes.c_void_p(h))

pid = int(sys.argv[1]) if len(sys.argv) > 1 else 3884
tid = int(sys.argv[2]) if len(sys.argv) > 2 else 1840
mods = modules(pid)
print("sampling tid=%d of pid=%d, 40 samples" % (tid, pid))
hits = collections.Counter()
detail = collections.Counter()
for i in range(40):
    r = sample(tid, mods)
    if r:
        hits[r[0]] += 1
        detail[(r[0], r[2])] += 1
    time.sleep(0.02)
print("=== module distribution ===")
for name, c in hits.most_common():
    print("  %-24s %d/40" % (name, c))
print("=== hottest offsets ===")
for (name, off), c in detail.most_common(10):
    print("  %-24s +0x%06X  x%d" % (name, off, c))

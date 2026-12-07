import ctypes, ctypes.wintypes as wt, struct, time, sys

kernel32 = ctypes.WinDLL('kernel32', use_last_error=True)
ntdll = ctypes.WinDLL('ntdll')

TH32CS_SNAPMODULE = 0x00000008
TH32CS_SNAPMODULE32 = 0x00000010
TH32CS_SNAPTHREAD = 0x00000004
INVALID_HANDLE_VALUE = ctypes.c_void_p(-1).value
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

def modules(pid):
    snap = kernel32.CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, pid)
    if snap == INVALID_HANDLE_VALUE:
        print("snapshot failed err=%d" % ctypes.get_last_error()); return []
    me = MODULEENTRY32(); me.dwSize = ctypes.sizeof(me)
    out = []
    ok = kernel32.Module32First(snap, ctypes.byref(me))
    while ok:
        out.append((me.modBaseAddr or 0, me.modBaseSize, me.szModule.decode('latin1')))
        ok = kernel32.Module32Next(snap, ctypes.byref(me))
    kernel32.CloseHandle(snap)
    return out

def threads(pid):
    snap = kernel32.CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0)
    te = THREADENTRY32(); te.dwSize = ctypes.sizeof(te)
    ids = []
    ok = kernel32.Thread32First(snap, ctypes.byref(te))
    while ok:
        if te.th32OwnerProcessID == pid:
            ids.append(te.th32ThreadID)
        ok = kernel32.Thread32Next(snap, ctypes.byref(te))
    kernel32.CloseHandle(snap)
    return ids

def thread_cpu(tid):
    h = kernel32.OpenThread(THREAD_QUERY_INFORMATION, False, tid)
    if not h: return None, None
    c = wt.FILETIME(); e = wt.FILETIME(); k = wt.FILETIME(); u = wt.FILETIME()
    startAddr = ctypes.c_void_p(0)
    try:
        if kernel32.GetThreadTimes(wt.HANDLE(h), ctypes.byref(c), ctypes.byref(e), ctypes.byref(k), ctypes.byref(u)):
            cpu = ((k.dwHighDateTime << 32) | k.dwLowDateTime) + ((u.dwHighDateTime << 32) | u.dwLowDateTime)
        else:
            cpu = 0
        ntdll.NtQueryInformationThread(ctypes.c_void_p(h), 9, ctypes.byref(startAddr), ctypes.sizeof(ctypes.c_void_p), None)
    finally:
        kernel32.CloseHandle(ctypes.c_void_p(h))
    return cpu, (startAddr.value or 0)

pid = int(sys.argv[1]) if len(sys.argv) > 1 else 3884
mods = modules(pid)
print("=== modules of pid %d : %d ===" % (pid, len(mods)))
interesting = [m for m in mods if any(s in m[2].lower() for s in ('flash', 'easyclock', 'mshtml', 'jscript', 'vbscript'))]
for base, size, name in sorted(interesting):
    print("  %-32s base=0x%08X size=%d" % (name, base, size))

tids = threads(pid)
print("=== threads: %d ===" % len(tids))
first = {}
for t in tids:
    cpu, sa = thread_cpu(t)
    first[t] = (cpu or 0, sa or 0)
time.sleep(3.0)
rows = []
for t in tids:
    cpu2, sa = thread_cpu(t)
    if cpu2 is None: continue
    c1, sa1 = first[t]
    delta = cpu2 - c1
    name = "?"
    for base, size, mn in mods:
        if base <= sa1 < base + size:
            name = mn; break
    rows.append((delta, t, sa1, name))
rows.sort(reverse=True)
print("=== per-thread CPU over 3s (top 12) ===")
for delta, t, sa, name in rows[:12]:
    print("  tid=%-6d cpu=%8.0f ms (%5.1f%% core)  start=0x%08X  in=%s" % (t, delta, delta / 3000 * 100, sa, name))
print("total=%.0f ms" % sum(r[0] for r in rows))

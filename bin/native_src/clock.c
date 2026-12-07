// EasyLauncher's process-local clock. No HYOL or original launcher's code/binary is used.
#include "common.h"
#include "vendor/minhook/include/MinHook.h"
#include <sddl.h>
#include <math.h>
#include <mmsystem.h>
#include <stdatomic.h>
#include <stdlib.h>

#define SCALED_CLOCK INT64_MIN

typedef BOOL (WINAPI *QpcFn)(LARGE_INTEGER *);
typedef ULONGLONG (WINAPI *Tick64Fn)(void);
typedef DWORD (WINAPI *Tick32Fn)(void);
static QpcFn real_qpc;
static Tick64Fn real_tick64;
static Tick32Fn real_tick32, real_time;
static SRWLOCK clock_lock = SRWLOCK_INIT;
static LONGLONG origin, frequency;
static _Atomic int64_t anchor_real, anchor_virtual;
static _Atomic uint64_t clock_version;
static ULONGLONG origin_tick64;
static DWORD origin_tick32, origin_time, owner_pid;
static _Atomic double rate = 1;
// At 1x, all four hooks use the real QPC plus the accumulated virtual offset.
// x64 atomic reads of this value do not take the clock lock.
static _Atomic int64_t clock_offset;
static _Atomic int64_t hits;
static int hooks;
static HANDLE owner_handle;
// 钩子是否已挂上（1x 时不挂，避免常驻开销；也少一层和游戏抢时钟的嫌疑）
static volatile int hooks_enabled;
static volatile int hooks_ready;
static volatile int period_raised;
// 极简模式：只挂 5 个基础时间钩子（QPC/GetTickCount/GetTickCount64/timeGetTime/Sleep），
// 由环境变量 EASYCLOCK_MINIMAL=1 打开，用于和全量 21 个钩子做对照实验。
static int minimal_mode;

static LONGLONG project(LONGLONG now, LONGLONG base, LONGLONG virtual_base, double factor) {
    return virtual_base + (LONGLONG)((double)(now - base) * factor);
}
static LONGLONG virtual_now(void) {
    LARGE_INTEGER now;
    // Sample QPC inside one published mapping. A concurrent rate change
    // invalidates the sample even if it later restores the same rate.
    for (int attempt = 0; attempt < 2; ++attempt) {
        uint64_t version = atomic_load_explicit(&clock_version, memory_order_acquire);
        if (version & 1) break;
        int64_t offset = atomic_load_explicit(&clock_offset, memory_order_relaxed);
        double factor = 1;
        int64_t base = 0, virtual_base = 0;
        if (offset == SCALED_CLOCK) {
            factor = atomic_load_explicit(&rate, memory_order_relaxed);
            base = atomic_load_explicit(&anchor_real, memory_order_relaxed);
            virtual_base = atomic_load_explicit(&anchor_virtual, memory_order_relaxed);
        }
        real_qpc(&now);
        atomic_thread_fence(memory_order_acquire);
        if (atomic_load_explicit(&clock_version, memory_order_relaxed) != version) continue;
        if (offset != SCALED_CLOCK) return now.QuadPart + offset;
        atomic_fetch_add_explicit(&hits, 1, memory_order_relaxed);
        return project(now.QuadPart, base, virtual_base, factor);
    }
    AcquireSRWLockShared(&clock_lock);
    real_qpc(&now);
    double factor = atomic_load_explicit(&rate, memory_order_relaxed);
    LONGLONG value = factor == 1 ? now.QuadPart + atomic_load_explicit(&clock_offset, memory_order_relaxed) :
        project(now.QuadPart, atomic_load_explicit(&anchor_real, memory_order_relaxed), atomic_load_explicit(&anchor_virtual, memory_order_relaxed), factor);
    if (factor != 1) atomic_fetch_add_explicit(&hits, 1, memory_order_relaxed);
    ReleaseSRWLockShared(&clock_lock);
    return value;
}
static void apply_enabled(void);
static void set_rate(double next) {
    AcquireSRWLockExclusive(&clock_lock);
    double previous = atomic_load_explicit(&rate, memory_order_relaxed);
    if (next != previous) {
        // Mark the mapping incomplete before sampling the boundary. The new
        // mapping starts at the old mapping's value at that same instant.
        atomic_fetch_add_explicit(&clock_version, 1, memory_order_seq_cst);
        LARGE_INTEGER now; real_qpc(&now);
        int64_t base = atomic_load_explicit(&anchor_real, memory_order_relaxed);
        int64_t virtual_base = atomic_load_explicit(&anchor_virtual, memory_order_relaxed);
        int64_t at_change = previous == 1 ? now.QuadPart + atomic_load_explicit(&clock_offset, memory_order_relaxed) :
            project(now.QuadPart, base, virtual_base, previous);
        atomic_store_explicit(&anchor_virtual, at_change, memory_order_relaxed);
        atomic_store_explicit(&anchor_real, now.QuadPart, memory_order_relaxed);
        atomic_store_explicit(&rate, next, memory_order_relaxed);
        atomic_store_explicit(&clock_offset, next == 1 ? at_change - now.QuadPart : SCALED_CLOCK, memory_order_relaxed);
        atomic_fetch_add_explicit(&clock_version, 1, memory_order_release);
    }
    ReleaseSRWLockExclusive(&clock_lock);
    apply_enabled();
}

// 按当前倍率决定钩子是挂上还是摘掉：
//   1.0x  → 全部禁用，进程回到完全原生状态（零开销、零干扰）
//   其它  → 全部启用，并把系统定时器精度提到 1ms（否则缩放后的 1~5ms 等待实际仍是 15.6ms）
static void apply_enabled(void) {
    // 重要：**绝对不能在运行时 MH_DisableHook**。
    // MinHook 摘钩子时会挂起进程内所有线程来还原指令；Flash 的渲染线程几乎时刻
    // 都在调 QueryPerformanceCounter，一旦被挂起在钩子内部就会整体死锁 ——
    // 表现就是从 5x 回 1x 时人物定格、连新窗口都加载不出来。
    // 所以：第一次用到倍速时挂上钩子，之后永不摘除。回到 1x 时钩子只是读一个
    // 原子变量判断倍率==1，开销几个周期，可以忽略。
    if (!hooks_ready || hooks_enabled) return;
    double r = atomic_load_explicit(&rate, memory_order_relaxed);
    if (r == 1.0) return;                 // 还没用过倍速，先不挂（零开销）
    if (MH_EnableHook(MH_ALL_HOOKS) == MH_OK) {
        hooks_enabled = 1;
        if (!period_raised) { timeBeginPeriod(1); period_raised = 1; }
    }
}
static BOOL WINAPI hooked_qpc(LARGE_INTEGER *out) {
    if (!out) return real_qpc(out);
    out->QuadPart = virtual_now(); return TRUE;
}
static ULONGLONG elapsed_ms(void) {
    return (ULONGLONG)((double)(virtual_now() - origin) * 1000.0 / (double)frequency);
}
static ULONGLONG WINAPI hooked_tick64(void) {
    return origin_tick64 + elapsed_ms();
}
static DWORD WINAPI hooked_tick32(void) {
    return origin_tick32 + (DWORD)elapsed_ms();
}
static DWORD WINAPI hooked_time(void) {
    return origin_time + (DWORD)elapsed_ms();
}

// ---- 额外一层：把等待类 API 的超时也按倍率缩短 ----
// 只放大时钟会遇到引擎"每帧最多吃 N 毫秒"的钳制，倍率再高也没用；
// 让 Sleep/Wait 的时间片一起变小，帧率才会跟着上去。
typedef void (WINAPI *SleepFn)(DWORD);
typedef DWORD (WINAPI *SleepExFn)(DWORD, BOOL);
typedef DWORD (WINAPI *WaitOneFn)(HANDLE, DWORD);
typedef DWORD (WINAPI *WaitManyFn)(DWORD, const HANDLE *, BOOL, DWORD);
typedef DWORD (WINAPI *WaitManyExFn)(DWORD, const HANDLE *, BOOL, DWORD, BOOL);
typedef DWORD (WINAPI *MsgWaitFn)(DWORD, const HANDLE *, BOOL, DWORD, DWORD);
typedef DWORD (WINAPI *MsgWaitExFn)(DWORD, const HANDLE *, DWORD, DWORD, DWORD);

static SleepFn real_sleep;
static SleepExFn real_sleepex;
static WaitOneFn real_waitone;
static WaitManyFn real_waitmany;
static WaitManyExFn real_waitmanyex;
static MsgWaitFn real_msgwait;
static MsgWaitExFn real_msgwaitex;

static DWORD scale_timeout(DWORD ms) {
    if (ms == 0 || ms == INFINITE) return ms;
    double factor = atomic_load_explicit(&rate, memory_order_relaxed);
    if (factor <= 1.0) return ms;              // 减速时不动等待时间，免得卡顿
    double v = (double)ms / factor;
    if (v < 1) v = 1;
    return (DWORD)v;
}
static void WINAPI hooked_sleep(DWORD ms) { real_sleep(scale_timeout(ms)); }
static DWORD WINAPI hooked_sleepex(DWORD ms, BOOL alertable) { return real_sleepex(scale_timeout(ms), alertable); }
static DWORD WINAPI hooked_waitone(HANDLE h, DWORD ms) { return real_waitone(h, scale_timeout(ms)); }
static DWORD WINAPI hooked_waitmany(DWORD n, const HANDLE *hs, BOOL all, DWORD ms) {
    return real_waitmany(n, hs, all, scale_timeout(ms));
}
static DWORD WINAPI hooked_waitmanyex(DWORD n, const HANDLE *hs, BOOL all, DWORD ms, BOOL alertable) {
    return real_waitmanyex(n, hs, all, scale_timeout(ms), alertable);
}
static DWORD WINAPI hooked_msgwait(DWORD n, const HANDLE *hs, BOOL all, DWORD ms, DWORD mask) {
    return real_msgwait(n, hs, all, scale_timeout(ms), mask);
}
static DWORD WINAPI hooked_msgwaitex(DWORD n, const HANDLE *hs, DWORD ms, DWORD mask, DWORD flags) {
    return real_msgwaitex(n, hs, scale_timeout(ms), mask, flags);
}

// 定时器类：切场景后游戏可能改用这一类，周期也要按倍率缩短
typedef UINT_PTR (WINAPI *SetTimerFn)(HWND, UINT_PTR, UINT, TIMERPROC);
typedef MMRESULT (WINAPI *TimeSetEventFn)(UINT, UINT, LPTIMECALLBACK, DWORD_PTR, UINT);
static SetTimerFn real_settimer;
static TimeSetEventFn real_timesetevent;

static UINT scale_period(UINT ms) {
    if (ms == 0 || ms == 0xFFFFFFFFu) return ms;
    double factor = atomic_load_explicit(&rate, memory_order_relaxed);
    if (factor <= 1.0) return ms;
    double v = (double)ms / factor;
    if (v < 1) v = 1;
    return (UINT)v;
}
static UINT_PTR WINAPI hooked_settimer(HWND w, UINT_PTR id, UINT elapse, TIMERPROC proc) {
    return real_settimer(w, id, scale_period(elapse), proc);
}
static MMRESULT WINAPI hooked_timesetevent(UINT delay, UINT res, LPTIMECALLBACK cb, DWORD_PTR user, UINT flags) {
    return real_timesetevent(scale_period(delay), res, cb, user, flags);
}

static LPVOID targets[32];
static BOOL add_hook(HMODULE module, const char *name, LPVOID detour, LPVOID *original) {
    LPVOID target = (LPVOID)GetProcAddress(module, name);
    if (!target) return FALSE;
    for (int i = 0; i < hooks; i++) if (targets[i] == target) return TRUE;
    LPVOID trampoline;
    if (MH_CreateHook(target, detour, &trampoline) != MH_OK) return FALSE;
    if (original) *original = trampoline;
    targets[hooks++] = target;
    return TRUE;
}
static BOOL initialize_clock(void) {
    HMODULE kernel = GetModuleHandleW(L"kernel32.dll");
    HMODULE base = GetModuleHandleW(L"kernelbase.dll");
    HMODULE winmm = LoadLibraryW(L"winmm.dll");
    if (!kernel || !winmm || MH_Initialize() != MH_OK) return FALSE;
    if (!base) base = kernel;
    HMODULE qpc_module = GetProcAddress(base, "QueryPerformanceCounter") ? base : kernel;
    real_qpc = (QpcFn)(void *)GetProcAddress(qpc_module, "QueryPerformanceCounter");
    real_tick64 = (Tick64Fn)(void *)GetProcAddress(kernel, "GetTickCount64");
    real_tick32 = (Tick32Fn)(void *)GetProcAddress(kernel, "GetTickCount");
    real_time = (Tick32Fn)(void *)GetProcAddress(winmm, "timeGetTime");
    if (!real_qpc || !real_tick64 || !real_tick32 || !real_time) return FALSE;
    LARGE_INTEGER now, freq;
    if (!QueryPerformanceFrequency(&freq) || freq.QuadPart <= 0 || !real_qpc(&now)) return FALSE;
    frequency = freq.QuadPart; origin = now.QuadPart;
    atomic_store_explicit(&anchor_real, origin, memory_order_relaxed);
    atomic_store_explicit(&anchor_virtual, origin, memory_order_relaxed);
    origin_tick64 = real_tick64(); origin_tick32 = real_tick32(); origin_time = real_time();
    if (!add_hook(qpc_module, "QueryPerformanceCounter", (LPVOID)hooked_qpc, (LPVOID *)&real_qpc) ||
        !add_hook(kernel, "GetTickCount64", (LPVOID)hooked_tick64, NULL) ||
        !add_hook(kernel, "GetTickCount", (LPVOID)hooked_tick32, NULL) ||
        !add_hook(winmm, "timeGetTime", (LPVOID)hooked_time, NULL)) {
        MH_Uninitialize(); return FALSE;
    }
    // Kernel32 exports can forward to KernelBase; only hook distinct addresses once.
    if (base) {
        add_hook(base, "QueryPerformanceCounter", (LPVOID)hooked_qpc, NULL);
        add_hook(base, "GetTickCount64", (LPVOID)hooked_tick64, NULL);
        add_hook(base, "GetTickCount", (LPVOID)hooked_tick32, NULL);
    }
    add_hook(kernel, "QueryPerformanceCounter", (LPVOID)hooked_qpc, NULL);

    // 等待类 API：kernel32 里很多是"转发器"，直接挂在转发器上会让蹦床指回自己（自递归→秒崩）。
    // 所以按它处理 QPC 的写法：先在 kernelbase 里挂真实现，并让 add_hook 把 real_* 换成蹦床；
    // 再单独补一次 kernel32 的转发器（不给 original）。
    HMODULE user = GetModuleHandleW(L"user32.dll");
    real_sleep = (SleepFn)(void *)GetProcAddress(base, "Sleep");
    real_sleepex = (SleepExFn)(void *)GetProcAddress(base, "SleepEx");
    real_waitone = (WaitOneFn)(void *)GetProcAddress(base, "WaitForSingleObject");
    real_waitmany = (WaitManyFn)(void *)GetProcAddress(base, "WaitForMultipleObjects");
    real_waitmanyex = (WaitManyExFn)(void *)GetProcAddress(base, "WaitForMultipleObjectsEx");
    if (real_sleep) { add_hook(base, "Sleep", (LPVOID)hooked_sleep, (LPVOID *)&real_sleep);
                      add_hook(kernel, "Sleep", (LPVOID)hooked_sleep, NULL); }
    if (real_sleepex) { add_hook(base, "SleepEx", (LPVOID)hooked_sleepex, (LPVOID *)&real_sleepex);
                        add_hook(kernel, "SleepEx", (LPVOID)hooked_sleepex, NULL); }
    if (real_waitone) { add_hook(base, "WaitForSingleObject", (LPVOID)hooked_waitone, (LPVOID *)&real_waitone);
                        add_hook(kernel, "WaitForSingleObject", (LPVOID)hooked_waitone, NULL); }
    if (real_waitmany) { add_hook(base, "WaitForMultipleObjects", (LPVOID)hooked_waitmany, (LPVOID *)&real_waitmany);
                         add_hook(kernel, "WaitForMultipleObjects", (LPVOID)hooked_waitmany, NULL); }
    if (real_waitmanyex) { add_hook(base, "WaitForMultipleObjectsEx", (LPVOID)hooked_waitmanyex, (LPVOID *)&real_waitmanyex);
                           add_hook(kernel, "WaitForMultipleObjectsEx", (LPVOID)hooked_waitmanyex, NULL); }
    if (user) {
        real_msgwait = (MsgWaitFn)(void *)GetProcAddress(user, "MsgWaitForMultipleObjects");
        real_msgwaitex = (MsgWaitExFn)(void *)GetProcAddress(user, "MsgWaitForMultipleObjectsEx");
        if (real_msgwait) add_hook(user, "MsgWaitForMultipleObjects", (LPVOID)hooked_msgwait, (LPVOID *)&real_msgwait);
        if (real_msgwaitex) add_hook(user, "MsgWaitForMultipleObjectsEx", (LPVOID)hooked_msgwaitex, (LPVOID *)&real_msgwaitex);
    }

    // 极简模式到此为止：只保留 4 个时钟钩子 + Sleep。
    // 实测对照用，默认关（EASYCLOCK_MINIMAL=1 才开）。
    const char *minenv = getenv("EASYCLOCK_MINIMAL");
    minimal_mode = (minenv && minenv[0] == '1') ? 1 : 0;
    if (minimal_mode) {
        if (real_sleep) add_hook(base, "Sleep", (LPVOID)hooked_sleep, (LPVOID *)&real_sleep);
        hooks_ready = 1;
        apply_enabled();
        return TRUE;
    }

    real_settimer = (SetTimerFn)(void *)GetProcAddress(user, "SetTimer");
    if (real_settimer) add_hook(user, "SetTimer", (LPVOID)hooked_settimer, (LPVOID *)&real_settimer);
    real_timesetevent = (TimeSetEventFn)(void *)GetProcAddress(winmm, "timeSetEvent");
    if (real_timesetevent) add_hook(winmm, "timeSetEvent", (LPVOID)hooked_timesetevent, (LPVOID *)&real_timesetevent);

    hooks_ready = 1;
    apply_enabled();
    return TRUE;
}

// Only the launching user and SYSTEM can open this local, per-owner/per-target pipe.
static PSECURITY_DESCRIPTOR pipe_security(void) {
    HANDLE token; DWORD bytes = 0;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return NULL;
    GetTokenInformation(token, TokenUser, NULL, 0, &bytes);
    TOKEN_USER *user = (TOKEN_USER *)LocalAlloc(LPTR, bytes);
    LPWSTR sid = NULL; PSECURITY_DESCRIPTOR descriptor = NULL;
    if (user && GetTokenInformation(token, TokenUser, user, bytes, &bytes) &&
        ConvertSidToStringSidW(user->User.Sid, &sid)) {
        wchar_t sddl[256]; swprintf(sddl, 256, L"D:P(A;;GA;;;%ls)(A;;GA;;;SY)", sid);
        ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, SDDL_REVISION_1, &descriptor, NULL);
    }
    if (sid) LocalFree(sid);
    if (user) LocalFree(user);
    CloseHandle(token); return descriptor;
}
static BOOL complete_io(HANDLE pipe, OVERLAPPED *ov, BOOL immediate, DWORD *bytes) {
    if (!immediate) {
        if (GetLastError() != ERROR_IO_PENDING) return FALSE;
        HANDLE wait[] = {ov->hEvent, owner_handle};
        if (WaitForMultipleObjects(2, wait, FALSE, 2500) != WAIT_OBJECT_0) {
            CancelIoEx(pipe, ov); GetOverlappedResult(pipe, ov, bytes, TRUE); return FALSE;
        }
    }
    return GetOverlappedResult(pipe, ov, bytes, FALSE);
}
static DWORD WINAPI serve(LPVOID unused) {
    (void)unused;
    owner_pid = parent_pid(GetCurrentProcessId());
    if (!owner_pid) return 1;
    owner_handle = OpenProcess(SYNCHRONIZE, FALSE, owner_pid);
    PSECURITY_DESCRIPTOR security = pipe_security();
    if (!owner_handle || !security || !initialize_clock()) {
        if (owner_handle) CloseHandle(owner_handle);
        if (security) LocalFree(security);
        return 1;
    }
    wchar_t name[128]; pipe_name(name, 128, owner_pid, GetCurrentProcessId());
    SECURITY_ATTRIBUTES sa = {sizeof(sa), security, FALSE};
    HANDLE pipe = CreateNamedPipeW(name, PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED | FILE_FLAG_FIRST_PIPE_INSTANCE,
        PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS, 1, 1024, 256, 0, &sa);
    LocalFree(security);
    if (pipe == INVALID_HANDLE_VALUE) { set_rate(1); CloseHandle(owner_handle); return 1; }
    HANDLE event = CreateEventW(NULL, TRUE, FALSE, NULL);
    if (!event) { CloseHandle(pipe); set_rate(1); CloseHandle(owner_handle); return 1; }
    while (WaitForSingleObject(owner_handle, 0) == WAIT_TIMEOUT) {
        OVERLAPPED ov = {0}; ov.hEvent = event; ResetEvent(event);
        BOOL connected = ConnectNamedPipe(pipe, &ov);
        DWORD error = connected ? ERROR_SUCCESS : GetLastError(), bytes = 0;
        if (error == ERROR_IO_PENDING) {
            HANDLE wait[] = {event, owner_handle};
            if (WaitForMultipleObjects(2, wait, FALSE, INFINITE) != WAIT_OBJECT_0) {
                CancelIoEx(pipe, &ov); GetOverlappedResult(pipe, &ov, &bytes, TRUE); break;
            }
            connected = GetOverlappedResult(pipe, &ov, &bytes, FALSE);
        } else connected = connected || error == ERROR_PIPE_CONNECTED;
        if (!connected) { DisconnectNamedPipe(pipe); continue; }
        char command[128] = {0}, reply[384];
        ZeroMemory(&ov, sizeof(ov)); ov.hEvent = event; ResetEvent(event);
        if (complete_io(pipe, &ov, ReadFile(pipe, command, sizeof(command)-1, NULL, &ov), &bytes)) {
            double requested; int used = 0;
            BOOL valid = !strcmp(command, "status");
            if (sscanf(command, "rate %lf%n", &requested, &used) == 1 && !command[used] &&
                isfinite(requested) && requested >= 0.1 && requested <= 20) {
                set_rate(requested); valid = TRUE;
            }
            // This pipe thread is the only writer of the rate.
            double current = atomic_load_explicit(&rate, memory_order_relaxed);
            LONG64 scaled_hits = atomic_load_explicit(&hits, memory_order_relaxed);
            int size = snprintf(reply, sizeof(reply),
                "{\"ok\":%s,\"ready\":true,\"pid\":%lu,\"owner\":%lu,\"rate\":%.8g,\"hooks\":%d,\"hits\":%lld}",
                valid ? "true" : "false", GetCurrentProcessId(), owner_pid, current, hooks,
                (long long)scaled_hits);
            ZeroMemory(&ov, sizeof(ov)); ov.hEvent = event; ResetEvent(event);
            if (complete_io(pipe, &ov, WriteFile(pipe, reply, (DWORD)size, NULL, &ov), &bytes)) {
                // Acknowledgement avoids discarding a buffered reply on DisconnectNamedPipe.
                char ack;
                ZeroMemory(&ov, sizeof(ov)); ov.hEvent = event; ResetEvent(event);
                complete_io(pipe, &ov, ReadFile(pipe, &ack, 1, NULL, &ov), &bytes);
            }
        }
        DisconnectNamedPipe(pipe);
    }
    set_rate(1); CloseHandle(event); CloseHandle(pipe); CloseHandle(owner_handle); return 0;
}
// ---- 宿主（我们的 GameProc.exe）直接调用的导出层，逻辑与上面完全一致 ----
__declspec(dllexport) int __cdecl EasyClockStart(void) {
    return initialize_clock() ? 0 : 1;
}
__declspec(dllexport) void __cdecl EasyClockSetRate(double r) {
    if (isfinite(r) && r >= 0.1 && r <= 20) set_rate(r);
}
__declspec(dllexport) double __cdecl EasyClockGetRate(void) {
    return atomic_load_explicit(&rate, memory_order_relaxed);
}
__declspec(dllexport) int __cdecl EasyClockHookCount(void) { return hooks; }
__declspec(dllexport) int __cdecl EasyClockEnabled(void) { return hooks_enabled; }
__declspec(dllexport) int __cdecl EasyClockMinimal(void) { return minimal_mode; }
__declspec(dllexport) void __cdecl EasyClockResetHits(void) {
    atomic_store_explicit(&hits, 0, memory_order_relaxed);
}
__declspec(dllexport) long long __cdecl EasyClockHits(void) {
    return (long long)atomic_load_explicit(&hits, memory_order_relaxed);
}

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID reserved) {
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        // 我们的宿主进程会调 EasyClockStart()；不在这里自动起管道线程。
        DisableThreadLibraryCalls(instance);
    }
    return TRUE;
}

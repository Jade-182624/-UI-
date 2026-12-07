#ifndef EASY_SPEED_COMMON_H
#define EASY_SPEED_COMMON_H
#define WIN32_LEAN_AND_MEAN
#define _WIN32_WINNT 0x0601
#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <stdint.h>
#include <wchar.h>
#include <string.h>
#include <math.h>

static inline DWORD parent_pid(DWORD pid) {
    HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snapshot == INVALID_HANDLE_VALUE) return 0;
    PROCESSENTRY32W entry = {0}; entry.dwSize = sizeof(entry);
    DWORD parent = 0;
    if (Process32FirstW(snapshot, &entry)) do {
        if (entry.th32ProcessID == pid) { parent = entry.th32ParentProcessID; break; }
    } while (Process32NextW(snapshot, &entry));
    CloseHandle(snapshot); return parent;
}
static inline void pipe_name(wchar_t *out, size_t count, DWORD owner, DWORD pid) {
    swprintf(out, count, L"\\\\.\\pipe\\EasyLauncher.Clock.v1.%lu.%lu", owner, pid);
}
#endif

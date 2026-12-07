#include "common.h"
#include <stdlib.h>
#include <psapi.h>

// Match only a caller-supplied random tab marker in resident private pages of our
// own child process. No memory contents leave this function or are written to disk.
static BOOL has_marker(DWORD pid, const wchar_t *token) {
    char ascii[96]; size_t length = wcslen(token);
    if (length < 32 || length > 80 || wcsncmp(token, L"ELTAB_", 6)) return FALSE;
    for (size_t i = 0; i < length; i++) {
        if (!((token[i] >= L'a' && token[i] <= L'f') || (token[i] >= L'0' && token[i] <= L'9') || i < 6)) return FALSE;
        ascii[i] = (char)token[i];
    }
    HANDLE process = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, FALSE, pid);
    if (!process) return FALSE;
    const SIZE_T window = 1024 * 1024, overlap = length * 2;
    BYTE *buffer = (BYTE *)malloc(window + 256);
    PSAPI_WORKING_SET_EX_INFORMATION pages[256];
    SYSTEM_INFO info; GetSystemInfo(&info);
    BYTE *address = NULL, *last_end = NULL; SIZE_T carry = 0, scanned = 0;
    BOOL found = FALSE; ULONGLONG started = GetTickCount64();
    MEMORY_BASIC_INFORMATION region;
    while (buffer && VirtualQueryEx(process, address, &region, sizeof(region)) == sizeof(region)) {
        BYTE *end = (BYTE *)region.BaseAddress + region.RegionSize;
        if (end <= address) break;
        DWORD protection = region.Protect & 0xff;
        if (region.State == MEM_COMMIT && region.Type == MEM_PRIVATE && !(region.Protect & PAGE_GUARD) &&
            (protection == PAGE_READWRITE || protection == PAGE_READONLY || protection == PAGE_WRITECOPY)) {
            for (BYTE *part = region.BaseAddress; part < end; ) {
                SIZE_T count = (SIZE_T)(end - part) / info.dwPageSize;
                if (count > 256) count = 256;
                if (!count) break;
                ZeroMemory(pages, sizeof(pages));
                for (SIZE_T i = 0; i < count; i++) pages[i].VirtualAddress = part + i * info.dwPageSize;
                if (QueryWorkingSetEx(process, pages, (DWORD)(count * sizeof(pages[0])))) {
                    for (SIZE_T i = 0; i < count; ) {
                        if (!pages[i].VirtualAttributes.Valid) { carry = 0; i++; continue; }
                        SIZE_T start = i; while (i < count && pages[i].VirtualAttributes.Valid) i++;
                        BYTE *source = part + start * info.dwPageSize;
                        SIZE_T bytes = (i - start) * info.dwPageSize, read = 0;
                        if (last_end != source) carry = 0;
                        if (ReadProcessMemory(process, source, buffer + carry, bytes, &read)) {
                            SIZE_T total = carry + read;
                            for (SIZE_T j = 0; j + length <= total; j++) {
                                if (buffer[j] != (BYTE)ascii[0]) continue;
                                if (!memcmp(buffer+j, ascii, length) || (j+length*2 <= total && !memcmp(buffer+j, token, length*2))) {
                                    found = TRUE; break;
                                }
                            }
                            carry = total < overlap ? total : overlap;
                            memmove(buffer, buffer + total - carry, carry); last_end = source + read; scanned += read;
                        } else { carry = 0; last_end = NULL; }
                        if (found || scanned > 512 * 1024 * 1024 || GetTickCount64() - started > 2000) goto finish;
                    }
                }
                part += count * info.dwPageSize;
            }
        }
        address = end;
    }
finish:
    free(buffer); CloseHandle(process); return found;
}

static int fail(const char *message) {
    fprintf(stderr, "%s (Win32=%lu)\n", message, GetLastError()); return 1;
}
static BOOL exchange(DWORD pid, DWORD owner, const char *command, char *reply, DWORD capacity) {
    wchar_t name[128]; pipe_name(name, 128, owner, pid);
    HANDLE pipe = CreateFileW(name, GENERIC_READ | GENERIC_WRITE, 0, NULL, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, NULL);
    if (pipe == INVALID_HANDLE_VALUE) return FALSE;
    ULONG server = 0;
    if (!GetNamedPipeServerProcessId(pipe, &server) || server != pid) { CloseHandle(pipe); return FALSE; }
    DWORD mode = PIPE_READMODE_MESSAGE; SetNamedPipeHandleState(pipe, &mode, NULL, NULL);
    HANDLE event = CreateEventW(NULL, TRUE, FALSE, NULL);
    if (!event) { CloseHandle(pipe); return FALSE; }
    BOOL ok = TRUE; DWORD bytes = 0;
    for (int stage = 0; stage < 3; stage++) {
        OVERLAPPED ov = {0}; ov.hEvent = event; ResetEvent(event);
        BOOL done = stage == 0 ? WriteFile(pipe, command, (DWORD)strlen(command), NULL, &ov) :
            stage == 1 ? ReadFile(pipe, reply, capacity - 1, NULL, &ov) : WriteFile(pipe, "!", 1, NULL, &ov);
        if (!done && (GetLastError() != ERROR_IO_PENDING || WaitForSingleObject(event, 3000) != WAIT_OBJECT_0)) {
            CancelIoEx(pipe, &ov); GetOverlappedResult(pipe, &ov, &bytes, TRUE); ok = FALSE; break;
        }
        if (!GetOverlappedResult(pipe, &ov, &bytes, FALSE)) { ok = FALSE; break; }
        if (stage == 1) reply[bytes] = 0;
    }
    CloseHandle(event); CloseHandle(pipe); return ok;
}
static LPVOID remote_loader(DWORD pid) {
    LPVOID local = (LPVOID)GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "LoadLibraryW");
    HMODULE module = NULL; wchar_t path[MAX_PATH];
    if (!local || !GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        (LPCWSTR)local, &module) || !GetModuleFileNameW(module, path, MAX_PATH)) return NULL;
    const wchar_t *leaf = wcsrchr(path, L'\\'); leaf = leaf ? leaf + 1 : path;
    HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, pid);
    if (snapshot == INVALID_HANDLE_VALUE) return NULL;
    MODULEENTRY32W entry = {0}; entry.dwSize = sizeof(entry); LPVOID remote = NULL;
    if (Module32FirstW(snapshot, &entry)) do {
        if (!_wcsicmp(entry.szModule, leaf)) { remote = entry.modBaseAddr + ((BYTE *)local - (BYTE *)module); break; }
    } while (Module32NextW(snapshot, &entry));
    CloseHandle(snapshot); return remote;
}
int wmain(int argc, wchar_t **argv) {
    if (argc < 4) return fail("Usage: inject|status|rate|identify TARGET_PID OWNER_PID [DLL|RATE|TOKEN]");
    DWORD pid = wcstoul(argv[2], NULL, 10), owner = wcstoul(argv[3], NULL, 10);
    // Never modify unrelated applications; the target must be a direct child of the specified owner.
    if (!pid || !owner || pid == owner || parent_pid(pid) != owner) return fail("Target is not an owned child process");
    if (!wcscmp(argv[1], L"identify") && argc == 5) {
        BOOL found = has_marker(pid, argv[4]);
        printf("{\"ok\":true,\"pid\":%lu,\"owner\":%lu,\"found\":%s}\n",pid,owner,found?"true":"false");
        return 0;
    }
    char reply[1024] = {0}, command[128];
    if (!wcscmp(argv[1], L"inject")) {
        if (argc != 5) return fail("Missing DLL path");
        if (exchange(pid, owner, "status", reply, sizeof(reply))) { puts(reply); return 0; }
        wchar_t dll[32768];
        DWORD length = GetFullPathNameW(argv[4], 32768, dll, NULL);
        if (!length || length >= 32768 || GetFileAttributesW(dll) == INVALID_FILE_ATTRIBUTES) return fail("DLL not found");
        LPVOID loader = remote_loader(pid);
        if (!loader) return fail("Cannot resolve target LoadLibraryW");
        HANDLE process = OpenProcess(PROCESS_CREATE_THREAD | PROCESS_QUERY_INFORMATION | PROCESS_VM_OPERATION |
            PROCESS_VM_WRITE | PROCESS_VM_READ | SYNCHRONIZE, FALSE, pid);
        if (!process) return fail("OpenProcess failed");
        BOOL wow = TRUE;
        if (!IsWow64Process(process, &wow) || wow) { CloseHandle(process); return fail("Expected x64 target"); }
        SIZE_T size = (wcslen(dll) + 1) * sizeof(wchar_t), written;
        LPVOID memory = VirtualAllocEx(process, NULL, size, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
        if (!memory || !WriteProcessMemory(process, memory, dll, size, &written) || written != size) {
            if (memory) VirtualFreeEx(process, memory, 0, MEM_RELEASE);
            CloseHandle(process); return fail("Cannot copy DLL path");
        }
        HANDLE thread = CreateRemoteThread(process, NULL, 0, (LPTHREAD_START_ROUTINE)loader, memory, 0, NULL);
        if (!thread) { VirtualFreeEx(process, memory, 0, MEM_RELEASE); CloseHandle(process); return fail("CreateRemoteThread failed"); }
        DWORD waited = WaitForSingleObject(thread, 10000);
        // On timeout the loader might still be reading its argument. Leave it allocated until process exit.
        if (waited == WAIT_OBJECT_0) VirtualFreeEx(process, memory, 0, MEM_RELEASE);
        CloseHandle(thread); CloseHandle(process);
        if (waited != WAIT_OBJECT_0) return fail("DLL load timed out");
        for (int i = 0; i < 60; i++) {
            if (exchange(pid, owner, "status", reply, sizeof(reply))) { puts(reply); return 0; }
            Sleep(50);
        }
        return fail("Flash clock control did not become ready");
    }
    if (!wcscmp(argv[1], L"rate") && argc == 5) {
        wchar_t *end; double value = wcstod(argv[4], &end);
        if (*end || !isfinite(value) || value < 0.5 || value > 20) return fail("Rate must be 0.5..20");
        snprintf(command, sizeof(command), "rate %.8g", value);
    } else if (!wcscmp(argv[1], L"status") && argc == 4) strcpy(command, "status");
    else return fail("Invalid command");
    if (!exchange(pid, owner, command, reply, sizeof(reply))) return fail("Flash clock pipe unavailable");
    puts(reply); return strstr(reply, "\"ok\":true") ? 0 : 1;
}

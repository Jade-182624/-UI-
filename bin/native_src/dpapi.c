#include <windows.h>
#include <wincrypt.h>

static BOOL readInput(BYTE *bytes, DWORD capacity, DWORD *length) {
    HANDLE pipe = GetStdHandle(STD_INPUT_HANDLE);
    while (*length < capacity) {
        DWORD count;
        if (!ReadFile(pipe, bytes + *length, capacity - *length, &count, NULL)) {
            return GetLastError() == ERROR_BROKEN_PIPE;
        }
        if (!count) return TRUE;
        *length += count;
    }
    return FALSE;
}

void WINAPI dpapiEntry(void) {
    // The first input byte selects protect (0) or unprotect (1).
    static BYTE bytes[4096];
    DWORD length = 0;
    DATA_BLOB output = {0, NULL};
    BOOL ok = FALSE;
    if (readInput(bytes, sizeof(bytes), &length) && length > 1 && bytes[0] <= 1) {
        DATA_BLOB input = {length - 1, bytes + 1};
        ok = bytes[0]
            ? CryptUnprotectData(&input, NULL, NULL, NULL, NULL, CRYPTPROTECT_UI_FORBIDDEN, &output)
            : CryptProtectData(&input, NULL, NULL, NULL, NULL, CRYPTPROTECT_UI_FORBIDDEN, &output);
    }
    SecureZeroMemory(bytes, sizeof(bytes));
    if (!ok) ExitProcess(1);

    DWORD written;
    ok = WriteFile(GetStdHandle(STD_OUTPUT_HANDLE), output.pbData, output.cbData, &written, NULL)
        && written == output.cbData;
    SecureZeroMemory(output.pbData, output.cbData);
    LocalFree(output.pbData);
    ExitProcess(ok ? 0 : 1);
}

// Local test target: no game, network, credentials or third-party processes.
#include "common.h"
#include <mmsystem.h>

static volatile LONG stop_workers, backwards;
static DWORD WINAPI stress(LPVOID unused) {
    (void)unused;
    LARGE_INTEGER previous; QueryPerformanceCounter(&previous);
    ULONGLONG tick = GetTickCount64(); DWORD small = GetTickCount(), multimedia = timeGetTime();
    while (!InterlockedCompareExchange(&stop_workers, 0, 0)) {
        LARGE_INTEGER next; QueryPerformanceCounter(&next);
        ULONGLONG next_tick = GetTickCount64(); DWORD next_small = GetTickCount(), next_media = timeGetTime();
        if (next.QuadPart < previous.QuadPart || next_tick < tick ||
            (int32_t)(next_small-small) < 0 || (int32_t)(next_media-multimedia) < 0) InterlockedIncrement(&backwards);
        previous = next; tick = next_tick; small = next_small; multimedia = next_media;
    }
    return 0;
}
int main(void) {
    char command[32];
    setvbuf(stdout, NULL, _IONBF, 0);
    printf("{\"pid\":%lu}\n", GetCurrentProcessId());
    while (fgets(command, sizeof(command), stdin)) {
        if (!strncmp(command, "bench", 5)) {
            FILETIME creation, exit, kernel, before, after;
            LARGE_INTEGER now;
            volatile ULONGLONG sample = 0;
            GetProcessTimes(GetCurrentProcess(), &creation, &exit, &kernel, &before);
            for (int i = 0; i < 2000000; ++i) {
                QueryPerformanceCounter(&now);
                sample += (ULONGLONG)now.QuadPart + GetTickCount64() + GetTickCount() + timeGetTime();
            }
            GetProcessTimes(GetCurrentProcess(), &creation, &exit, &kernel, &after);
            ULONGLONG start = ((ULONGLONG)before.dwHighDateTime << 32) | before.dwLowDateTime;
            ULONGLONG end = ((ULONGLONG)after.dwHighDateTime << 32) | after.dwLowDateTime;
            printf("{\"cpuMs\":%.2f,\"calls\":8000000,\"sample\":%llu}\n", (double)(end-start)/10000.0, sample);
            continue;
        }
        if (!strncmp(command, "stress", 6)) {
            HANDLE workers[4]; InterlockedExchange(&stop_workers, 0); InterlockedExchange(&backwards, 0);
            for (int i = 0; i < 4; i++) workers[i] = CreateThread(NULL, 0, stress, NULL, 0, NULL);
            Sleep(1800); InterlockedExchange(&stop_workers, 1);
            WaitForMultipleObjects(4, workers, TRUE, INFINITE);
            for (int i = 0; i < 4; i++) CloseHandle(workers[i]);
            printf("{\"backwards\":%ld}\n", InterlockedCompareExchange(&backwards, 0, 0)); continue;
        }
        if (strncmp(command, "measure", 7)) break;
        LARGE_INTEGER a, b, frequency; ULONGLONG wall_a, wall_b;
        QueryPerformanceFrequency(&frequency); QueryUnbiasedInterruptTime(&wall_a); QueryPerformanceCounter(&a);
        ULONGLONG tick = GetTickCount64(); DWORD small = GetTickCount(), multimedia = timeGetTime();
        Sleep(300);
        DWORD media_delta = timeGetTime()-multimedia, small_delta = GetTickCount()-small;
        ULONGLONG tick_delta = GetTickCount64()-tick;
        QueryPerformanceCounter(&b); QueryUnbiasedInterruptTime(&wall_b);
        double wall_ms = (double)(wall_b-wall_a) / 10000.0;
        printf("{\"wallMs\":%.6f,\"qpc\":%.6f,\"tick64\":%.6f,\"tick32\":%.6f,\"timeGetTime\":%.6f}\n",
            wall_ms, (double)(b.QuadPart-a.QuadPart)*1000.0/(double)frequency.QuadPart/wall_ms,
            (double)tick_delta/wall_ms, (double)small_delta/wall_ms, (double)media_delta/wall_ms);
    }
    return 0;
}

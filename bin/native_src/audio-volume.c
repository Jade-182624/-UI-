#define _WIN32_WINNT 0x0601
#define COBJMACROS
#include <windows.h>
#include <initguid.h>
#include <audiopolicy.h>
#include <mmdeviceapi.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <stdlib.h>

typedef struct Pending {
    IAudioSessionControl *session;
    struct Pending *next;
} Pending;

typedef struct Manager {
    IAudioSessionManager2 *value;
    struct Manager *next;
} Manager;

typedef struct Audio {
    IAudioSessionNotification sessions;
    IMMNotificationClient endpoints;
    LONG refs;
    HANDLE wake;
    CRITICAL_SECTION lock;
    Pending *pending;
    LONG endpointsChanged, stopped, desired;
} Audio;

static ULONG retain(Audio *audio) { return InterlockedIncrement(&audio->refs); }
static ULONG release(Audio *audio) {
    ULONG remaining = InterlockedDecrement(&audio->refs);
    if (!remaining) {
        DeleteCriticalSection(&audio->lock);
        CloseHandle(audio->wake);
        free(audio);
    }
    return remaining;
}
static HRESULT query(Audio *audio, REFIID iid, void **out) {
    if (!out) return E_POINTER;
    if (IsEqualIID(iid, &IID_IUnknown) || IsEqualIID(iid, &IID_IAudioSessionNotification)) *out = &audio->sessions;
    else if (IsEqualIID(iid, &IID_IMMNotificationClient)) *out = &audio->endpoints;
    else { *out = NULL; return E_NOINTERFACE; }
    retain(audio);
    return S_OK;
}
static HRESULT STDMETHODCALLTYPE querySession(IAudioSessionNotification *self, REFIID iid, void **out) {
    return query(CONTAINING_RECORD(self, Audio, sessions), iid, out);
}
static ULONG STDMETHODCALLTYPE retainSession(IAudioSessionNotification *self) {
    return retain(CONTAINING_RECORD(self, Audio, sessions));
}
static ULONG STDMETHODCALLTYPE releaseSession(IAudioSessionNotification *self) {
    return release(CONTAINING_RECORD(self, Audio, sessions));
}
static HRESULT STDMETHODCALLTYPE sessionCreated(IAudioSessionNotification *self, IAudioSessionControl *session) {
    Audio *audio = CONTAINING_RECORD(self, Audio, sessions);
    Pending *item = malloc(sizeof(*item));
    if (!item) return E_OUTOFMEMORY;
    EnterCriticalSection(&audio->lock);
    if (InterlockedCompareExchange(&audio->stopped, 0, 0)) {
        LeaveCriticalSection(&audio->lock);
        free(item);
        return S_OK;
    }
    IAudioSessionControl_AddRef(session);
    item->session = session;
    item->next = audio->pending;
    audio->pending = item;
    LeaveCriticalSection(&audio->lock);
    SetEvent(audio->wake);
    return S_OK;
}
static HRESULT STDMETHODCALLTYPE queryEndpoint(IMMNotificationClient *self, REFIID iid, void **out) {
    return query(CONTAINING_RECORD(self, Audio, endpoints), iid, out);
}
static ULONG STDMETHODCALLTYPE retainEndpoint(IMMNotificationClient *self) {
    return retain(CONTAINING_RECORD(self, Audio, endpoints));
}
static ULONG STDMETHODCALLTYPE releaseEndpoint(IMMNotificationClient *self) {
    return release(CONTAINING_RECORD(self, Audio, endpoints));
}
static HRESULT devicesChanged(IMMNotificationClient *self) {
    Audio *audio = CONTAINING_RECORD(self, Audio, endpoints);
    InterlockedExchange(&audio->endpointsChanged, TRUE);
    SetEvent(audio->wake);
    return S_OK;
}
static HRESULT STDMETHODCALLTYPE deviceState(IMMNotificationClient *self, LPCWSTR id, DWORD state) {
    (void)id; (void)state;
    return devicesChanged(self);
}
static HRESULT STDMETHODCALLTYPE deviceInventory(IMMNotificationClient *self, LPCWSTR id) {
    (void)id;
    return devicesChanged(self);
}
static HRESULT STDMETHODCALLTYPE defaultDevice(IMMNotificationClient *self, EDataFlow flow, ERole role, LPCWSTR id) {
    (void)role; (void)id;
    return flow == eRender ? devicesChanged(self) : S_OK;
}
static HRESULT STDMETHODCALLTYPE deviceProperty(IMMNotificationClient *self, LPCWSTR id, const PROPERTYKEY key) {
    (void)self; (void)id; (void)key;
    return S_OK;
}
static IAudioSessionNotificationVtbl sessionEvents = { querySession, retainSession, releaseSession, sessionCreated };
static IMMNotificationClientVtbl endpointEvents = {
    queryEndpoint, retainEndpoint, releaseEndpoint, deviceState, deviceInventory, deviceInventory, defaultDevice, deviceProperty,
};

// A process snapshot is shared across sessions in one update, and taken only on audio events or volume changes.
static BOOL belongsTo(DWORD pid, DWORD root, HANDLE snapshot) {
    for (unsigned depth = 0; pid && depth < 32; ++depth) {
        if (pid == root) return TRUE;
        if (snapshot == INVALID_HANDLE_VALUE) return FALSE;
        PROCESSENTRY32W row = { .dwSize = sizeof(row) };
        BOOL found = Process32FirstW(snapshot, &row);
        while (found && row.th32ProcessID != pid) found = Process32NextW(snapshot, &row);
        if (!found || row.th32ParentProcessID == pid) return FALSE;
        pid = row.th32ParentProcessID;
    }
    return FALSE;
}

static void applyVolume(IAudioSessionControl *session, DWORD root, unsigned percent, HANDLE snapshot) {
    IAudioSessionControl2 *control;
    if (FAILED(IAudioSessionControl_QueryInterface(session, &IID_IAudioSessionControl2, (void **)&control))) return;
    DWORD pid = 0;
    HRESULT result = IAudioSessionControl2_GetProcessId(control, &pid);
    IAudioSessionControl2_Release(control);
    if (result != S_OK || !belongsTo(pid, root, snapshot)) return;
    ISimpleAudioVolume *volume;
    if (FAILED(IAudioSessionControl_QueryInterface(session, &IID_ISimpleAudioVolume, (void **)&volume))) return;
    float current = 0.0f;
    const float level = percent / 100.0f;
    if (FAILED(ISimpleAudioVolume_GetMasterVolume(volume, &current)) || current != level)
        ISimpleAudioVolume_SetMasterVolume(volume, level, NULL);
    ISimpleAudioVolume_Release(volume);
}

static void clearManagers(Manager **head, Audio *audio) {
    while (*head) {
        Manager *item = *head;
        *head = item->next;
        IAudioSessionManager2_UnregisterSessionNotification(item->value, &audio->sessions);
        IAudioSessionManager2_Release(item->value);
        free(item);
    }
}

static void watchEndpoints(IMMDeviceEnumerator *devices, Manager **head, Audio *audio) {
    clearManagers(head, audio);
    IMMDeviceCollection *outputs;
    if (FAILED(IMMDeviceEnumerator_EnumAudioEndpoints(devices, eRender, DEVICE_STATE_ACTIVE, &outputs))) return;
    UINT count = 0;
    IMMDeviceCollection_GetCount(outputs, &count);
    for (UINT i = 0; i < count; ++i) {
        IMMDevice *endpoint;
        if (FAILED(IMMDeviceCollection_Item(outputs, i, &endpoint))) continue;
        IAudioSessionManager2 *manager;
        HRESULT result = IMMDevice_Activate(endpoint, &IID_IAudioSessionManager2, CLSCTX_ALL, NULL, (void **)&manager);
        IMMDevice_Release(endpoint);
        if (FAILED(result)) continue;
        Manager *item = malloc(sizeof(*item));
        if (item && SUCCEEDED(IAudioSessionManager2_RegisterSessionNotification(manager, &audio->sessions))) {
            *item = (Manager){ manager, *head };
            *head = item;
        } else {
            free(item);
            IAudioSessionManager2_Release(manager);
        }
    }
    IMMDeviceCollection_Release(outputs);
}

static void applyExisting(IAudioSessionManager2 *manager, DWORD root, unsigned percent, HANDLE snapshot) {
    IAudioSessionEnumerator *sessions;
    if (FAILED(IAudioSessionManager2_GetSessionEnumerator(manager, &sessions))) return;
    int count = 0;
    IAudioSessionEnumerator_GetCount(sessions, &count);
    for (int i = 0; i < count; ++i) {
        IAudioSessionControl *session;
        if (SUCCEEDED(IAudioSessionEnumerator_GetSession(sessions, i, &session))) {
            applyVolume(session, root, percent, snapshot);
            IAudioSessionControl_Release(session);
        }
    }
    IAudioSessionEnumerator_Release(sessions);
}

static DWORD WINAPI readCommands(void *context) {
    Audio *audio = context;
    char line[32];
    unsigned volume;
    while (fgets(line, sizeof(line), stdin)) {
        if (sscanf(line, "SET %u", &volume) == 1 && volume <= 100) {
            InterlockedExchange(&audio->desired, volume);
            SetEvent(audio->wake);
        }
    }
    InterlockedExchange(&audio->stopped, TRUE);
    SetEvent(audio->wake);
    return 0;
}

static int run(DWORD root, HANDLE parent, unsigned initial) {
    IMMDeviceEnumerator *devices;
    if (FAILED(CoCreateInstance(&CLSID_MMDeviceEnumerator, NULL, CLSCTX_ALL, &IID_IMMDeviceEnumerator, (void **)&devices))) return 1;
    Audio *audio = malloc(sizeof(*audio));
    if (!audio) { IMMDeviceEnumerator_Release(devices); return 1; }
    *audio = (Audio){
        .sessions = { &sessionEvents }, .endpoints = { &endpointEvents }, .refs = 1,
        .wake = CreateEventW(NULL, FALSE, FALSE, NULL), .endpointsChanged = TRUE, .desired = initial,
    };
    if (!audio->wake) { free(audio); IMMDeviceEnumerator_Release(devices); return 1; }
    InitializeCriticalSection(&audio->lock);
    HRESULT registered = IMMDeviceEnumerator_RegisterEndpointNotificationCallback(devices, &audio->endpoints);
    HANDLE input = SUCCEEDED(registered) ? CreateThread(NULL, 0, readCommands, audio, 0, NULL) : NULL;
    HANDLE wakeEvents[] = { parent, audio->wake };
    Manager *managers = NULL;
    unsigned applied = 101;
    while (input && !InterlockedCompareExchange(&audio->stopped, 0, 0)) {
        const BOOL changed = InterlockedExchange(&audio->endpointsChanged, FALSE);
        if (changed) watchEndpoints(devices, &managers, audio);
        EnterCriticalSection(&audio->lock);
        Pending *pending = audio->pending;
        audio->pending = NULL;
        LeaveCriticalSection(&audio->lock);
        const unsigned volume = InterlockedCompareExchange(&audio->desired, 0, 0);
        const BOOL updateExisting = changed || applied != volume;
        if (updateExisting || pending) {
            HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (updateExisting) {
                for (Manager *item = managers; item; item = item->next) applyExisting(item->value, root, volume, snapshot);
                applied = volume;
            }
            while (pending) {
                Pending *item = pending;
                pending = item->next;
                applyVolume(item->session, root, volume, snapshot);
                IAudioSessionControl_Release(item->session);
                free(item);
            }
            if (snapshot != INVALID_HANDLE_VALUE) CloseHandle(snapshot);
        }
        if (WaitForMultipleObjects(2, wakeEvents, FALSE, INFINITE) == WAIT_OBJECT_0)
            ExitProcess(0);
    }
    clearManagers(&managers, audio);
    if (SUCCEEDED(registered)) IMMDeviceEnumerator_UnregisterEndpointNotificationCallback(devices, &audio->endpoints);
    IMMDeviceEnumerator_Release(devices);
    if (input) { WaitForSingleObject(input, INFINITE); CloseHandle(input); }
    EnterCriticalSection(&audio->lock);
    Pending *pending = audio->pending;
    audio->pending = NULL;
    LeaveCriticalSection(&audio->lock);
    while (pending) {
        Pending *item = pending;
        pending = item->next;
        IAudioSessionControl_Release(item->session);
        free(item);
    }
    release(audio);
    return input ? 0 : 1;
}

int main(int argc, char **argv) {
    if (argc != 3) return 2;
    const unsigned long root = strtoul(argv[1], NULL, 10);
    const unsigned long volume = strtoul(argv[2], NULL, 10);
    if (!root || volume > 100 || FAILED(CoInitializeEx(NULL, COINIT_MULTITHREADED))) return 2;
    HANDLE parent = OpenProcess(SYNCHRONIZE, FALSE, root);
    const int result = parent ? run(root, parent, volume) : 1;
    if (parent) CloseHandle(parent);
    CoUninitialize();
    return result;
}

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <bcrypt.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <wchar.h>

#if !defined(_M_IX86) && !defined(__i386__)
#error This dedicated server prototype requires Windows x86.
#endif

enum {
    ENGINE = 0x14d10a4, OBJECT_TABLE = 0x14bbd6c, NAME_TABLE = 0x14bbd90,
    WORLD = 0x14d5078, TICK_ADDRESS = 0x78d370, TICK_SLOT = 0xfc,
    PROCESS_EVENT_SLOT = 0xd0, HOSTFXR_LOAD_ASSEMBLY = 5
};

typedef void (__fastcall *EngineTick)(void *, void *, float);
typedef void (__thiscall *RunEvent)(void *, void *, void *, void *);
typedef void (__cdecl *ManagedTick)(float);

typedef struct {
    int32_t version, bytes;
    void *objects, *names, *world;
    const wchar_t *executable;
    void (__cdecl *log)(const char *);
    int (__cdecl *call_event)(void *, void *, void *, uint32_t *);
} ProbeHost;

static wchar_t exe_path[MAX_PATH], module_directory[MAX_PATH], log_path[MAX_PATH];
static EngineTick original_tick;
static ManagedTick managed_tick;
static ProbeHost host;
static BOOL startup_attempted, tick_seen;

static void __cdecl log_line(const char *text)
{
    if (!log_path[0]) return;
    HANDLE file = CreateFileW(log_path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL,
        OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (file == INVALID_HANDLE_VALUE) return;
    DWORD written;
    WriteFile(file, text, (DWORD)lstrlenA(text), &written, NULL);
    WriteFile(file, "\r\n", 2, &written, NULL);
    CloseHandle(file);
}

static BOOL join_path(wchar_t *out, const wchar_t *directory, const wchar_t *name)
{
    return swprintf(out, MAX_PATH, L"%ls\\%ls", directory, name) >= 0;
}

static BOOL supported_executable(void)
{
    static const BYTE expected[32] = {
        0x1f, 0xdc, 0xfc, 0x0b, 0x2f, 0xf7, 0x27, 0xd7, 0xa5, 0x89, 0x7a, 0x40, 0x79, 0xa3, 0xe3, 0xee,
        0x9c, 0x0d, 0x51, 0x8a, 0xe1, 0xf4, 0xad, 0x44, 0x73, 0xe0, 0xba, 0x2a, 0x43, 0x7d, 0x9a, 0xaa
    };
    HANDLE file = CreateFileW(exe_path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, NULL);
    if (file == INVALID_HANDLE_VALUE) return FALSE;
    BCRYPT_ALG_HANDLE algorithm = NULL;
    BCRYPT_HASH_HANDLE hash = NULL;
    BOOL matches = FALSE;
    BYTE buffer[32768], digest[32];
    DWORD read;

    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, NULL, 0) < 0 ||
        BCryptCreateHash(algorithm, &hash, NULL, 0, NULL, 0, 0) < 0) goto cleanup;
    for (;;) {
        if (!ReadFile(file, buffer, sizeof(buffer), &read, NULL)) goto cleanup;
        if (read == 0) break;
        if (BCryptHashData(hash, buffer, read, 0) < 0) goto cleanup;
    }
    matches = BCryptFinishHash(hash, digest, sizeof(digest), 0) >= 0 &&
        memcmp(expected, digest, sizeof(digest)) == 0;
cleanup:
    if (hash) BCryptDestroyHash(hash);
    if (algorithm) BCryptCloseAlgorithmProvider(algorithm, 0);
    CloseHandle(file);
    return matches;
}

static int __cdecl call_game_event(void *object, void *function, void *parameters, uint32_t *code)
{
    void **vtable = *(void ***)object;
    *code = 0;
    ((RunEvent)vtable[PROCESS_EVENT_SLOT / sizeof(void *)])(object, function, parameters, NULL);
    return 1;
}

typedef struct { size_t size; const wchar_t *host_path, *dotnet_root; } RuntimeParameters;
typedef int (__cdecl *InitRuntime)(const wchar_t *, const RuntimeParameters *, void **);
typedef int (__cdecl *GetDelegate)(void *, int, void **);
typedef int (__cdecl *CloseRuntime)(void *);
typedef int (__stdcall *LoadManaged)(const wchar_t *, const wchar_t *, const wchar_t *, const wchar_t *, void *, void **);
typedef ManagedTick (__cdecl *InitializeModule)(const ProbeHost *);

static BOOL locate_host(const wchar_t *root, wchar_t *host_path)
{
    wchar_t search[MAX_PATH], sdk[MAX_PATH], best[MAX_PATH] = L"";
    if (!join_path(sdk, root, L"host\\fxr") || !join_path(search, sdk, L"10.*")) return FALSE;
    WIN32_FIND_DATAW entry;
    HANDLE files = FindFirstFileW(search, &entry);
    if (files == INVALID_HANDLE_VALUE) return FALSE;
    unsigned best_minor = 0, best_patch = 0;
    do {
        if (!(entry.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) continue;
        unsigned minor, patch;
        wchar_t suffix;
        if (swscanf(entry.cFileName, L"10.%u.%u%lc", &minor, &patch, &suffix) != 2) continue;
        if (best[0] && (minor < best_minor || (minor == best_minor && patch <= best_patch))) continue;
        wchar_t directory[MAX_PATH], path[MAX_PATH];
        if (!join_path(directory, sdk, entry.cFileName) || !join_path(path, directory, L"hostfxr.dll") ||
            GetFileAttributesW(path) == INVALID_FILE_ATTRIBUTES) continue;
        wcscpy(best, path);
        best_minor = minor;
        best_patch = patch;
    } while (FindNextFileW(files, &entry));
    FindClose(files);
    if (!best[0]) return FALSE;
    wcscpy(host_path, best);
    return TRUE;
}

static ManagedTick start_managed(void)
{
    wchar_t root[MAX_PATH], fxr_path[MAX_PATH], config[MAX_PATH], assembly[MAX_PATH];
    DWORD size = GetEnvironmentVariableW(L"DOTNET_ROOT(x86)", root, MAX_PATH);
    if (!size || size >= MAX_PATH || !locate_host(root, fxr_path)) {
        log_line("HFDSP native bootstrap did not find portable .NET x86");
        return NULL;
    }
    if (!join_path(config, module_directory, L"Hfdsp.EngineProbe.runtimeconfig.json") ||
        !join_path(assembly, module_directory, L"Hfdsp.EngineProbe.dll")) return NULL;

    HMODULE fxr = LoadLibraryW(fxr_path);
    if (!fxr) return NULL;
    InitRuntime initialize = (InitRuntime)GetProcAddress(fxr, "hostfxr_initialize_for_runtime_config");
    GetDelegate get_delegate = (GetDelegate)GetProcAddress(fxr, "hostfxr_get_runtime_delegate");
    CloseRuntime close = (CloseRuntime)GetProcAddress(fxr, "hostfxr_close");
    if (!initialize || !get_delegate || !close) return NULL;
    const RuntimeParameters settings = {sizeof(settings), exe_path, root};
    void *context = NULL;
    if (initialize(config, &settings, &context) < 0 || !context) {
        log_line("HFDSP native bootstrap could not initialize hostfxr");
        return NULL;
    }
    LoadManaged load = NULL;
    int result = get_delegate(context, HOSTFXR_LOAD_ASSEMBLY, (void **)&load);
    close(context);
    if (result < 0 || !load) return NULL;

    InitializeModule initialize_probe = NULL;
    result = load(assembly, L"Hfdsp.EngineProbe.Loader, Hfdsp.EngineProbe", L"Initialize",
        (const wchar_t *)(intptr_t)-1, NULL, (void **)&initialize_probe);
    if (result < 0 || !initialize_probe) {
        log_line("HFDSP native bootstrap could not load the managed entry point");
        return NULL;
    }
    return initialize_probe(&host);
}

static void __fastcall on_engine_tick(void *engine, void *register_edx, float seconds)
{
    if (!tick_seen) {
        tick_seen = TRUE;
        log_line("HFDSP native bootstrap reached the first engine tick");
    }
    original_tick(engine, register_edx, seconds);
    if (!startup_attempted) {
        startup_attempted = TRUE;
        managed_tick = start_managed();
        log_line(managed_tick ? "HFDSP native bootstrap started the bot module" : "HFDSP native bootstrap could not start the bot module");
    }
    if (managed_tick) managed_tick(seconds);
}

static DWORD WINAPI attach_on_ready(void *unused)
{
    (void)unused;
    DWORD count = GetModuleFileNameW(NULL, exe_path, MAX_PATH);
    if (!count || count >= MAX_PATH) return 0;
    wchar_t *filename = wcsrchr(exe_path, L'\\');
    if (!filename || _wcsicmp(filename + 1, L"HFDedicated.exe") != 0) return 0;
    wchar_t bins[MAX_PATH];
    size_t length = (size_t)(filename - exe_path);
    wmemcpy(bins, exe_path, length);
    bins[length] = L'\0';
    if (!join_path(module_directory, bins, L"HfdspEngine") ||
        !join_path(log_path, module_directory, L"EngineProbe.log")) return 0;
    if (!supported_executable()) {
        log_line("HFDSP native bootstrap rejected the executable fingerprint");
        return 0;
    }
    log_line("HFDSP native bootstrap accepted the server build");

    uintptr_t image = (uintptr_t)GetModuleHandleW(NULL);
    host = (ProbeHost){1, sizeof(host), (void *)(image + OBJECT_TABLE), (void *)(image + NAME_TABLE),
        (void *)(image + WORLD), exe_path, log_line, call_game_event};
    for (unsigned attempt = 0; attempt < 400; ++attempt) {
        void *engine = *(void * volatile *)(image + ENGINE);
        if (!engine) { Sleep(50); continue; }
        void **slot = *(void ***)engine + TICK_SLOT / sizeof(void *);
        if (*slot != (void *)(image + TICK_ADDRESS)) break;

        DWORD flags, ignored;
        if (!VirtualProtect(slot, sizeof(*slot), PAGE_READWRITE, &flags)) break;
        original_tick = (EngineTick)(image + TICK_ADDRESS);
        void *before = InterlockedCompareExchangePointer(slot, (void *)on_engine_tick, (void *)original_tick);
        VirtualProtect(slot, sizeof(*slot), flags, &ignored);
        if (before == (void *)original_tick) {
            log_line("HFDSP native bootstrap bound the game tick");
            return 0;
        }
        break;
    }
    log_line("HFDSP native bootstrap could not bind the game tick");
    return 0;
}

typedef BOOL (WINAPI *SystemAlphaBlend)(HDC, int, int, int, int, HDC, int, int, int, int, BLENDFUNCTION);

BOOL WINAPI HfdspAlphaBlend(HDC target, int x, int y, int width, int height,
    HDC source, int sx, int sy, int sw, int sh, BLENDFUNCTION blend)
{
    wchar_t system[MAX_PATH], path[MAX_PATH];
    UINT length = GetSystemDirectoryW(system, MAX_PATH);
    if (!length || length >= MAX_PATH || !join_path(path, system, L"msimg32.dll")) return FALSE;
    HMODULE lib = LoadLibraryW(path);
    if (!lib) return FALSE;
    SystemAlphaBlend original = (SystemAlphaBlend)GetProcAddress(lib, "AlphaBlend");
    BOOL result = original && original != HfdspAlphaBlend && original(target, x, y, width, height, source, sx, sy, sw, sh, blend);
    FreeLibrary(lib);
    return result;
}

BOOL WINAPI DllMain(HINSTANCE dll, DWORD reason, void *reserved)
{
    (void)dll;
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        wchar_t team[3];
        wchar_t pipe[33];
        if (GetEnvironmentVariableW(L"HFDSP_BOTS_PIPE", pipe, 33) == 32 ||
            (GetEnvironmentVariableW(L"HFDSP_PROBE_TEAM", team, 3) == 1 && (team[0] == L'0' || team[0] == L'1'))) {
            HANDLE thread = CreateThread(NULL, 0, attach_on_ready, NULL, 0, NULL);
            if (thread) CloseHandle(thread);
        }
    }
    return TRUE;
}

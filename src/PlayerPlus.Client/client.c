#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>

#define APP_EXE L"PlayerPlus.App.exe"
#define PROFILE_VARIABLE L"PLAYERPLUS_PROFILE"
#define WAIT_FOR_PIPE_MS 3000

typedef struct
{
    char *data;
    size_t len, cap;
} Buffer;

static void put(Buffer *b, const char *s, size_t n)
{
    if (b->len + n + 1 > b->cap)
    {
        size_t cap = b->cap ? b->cap : 1024;
        while (b->len + n + 1 > cap) cap *= 2;
        char *data = realloc(b->data, cap);
        if (!data) ExitProcess(3);
        b->data = data;
        b->cap = cap;
    }
    memcpy(b->data + b->len, s, n);
    b->len += n;
    b->data[b->len] = 0;
}

static void puts_(Buffer *b, const char *s) { put(b, s, strlen(s)); }

static void put_json_string(Buffer *b, const wchar_t *s)
{
    int n = WideCharToMultiByte(CP_UTF8, 0, s, -1, NULL, 0, NULL, NULL);
    char *utf8 = malloc(n > 0 ? n : 1);
    if (!utf8) ExitProcess(3);
    if (n <= 0) utf8[0] = 0;
    else WideCharToMultiByte(CP_UTF8, 0, s, -1, utf8, n, NULL, NULL);

    puts_(b, "\"");
    for (const unsigned char *p = (const unsigned char *)utf8; *p; p++)
    {
        if (*p == '"') puts_(b, "\\\"");
        else if (*p == '\\') puts_(b, "\\\\");
        else if (*p < 0x20)
        {
            static const char hex[] = "0123456789abcdef";
            char esc[7] = { '\\', 'u', '0', '0', hex[*p >> 4], hex[*p & 15], 0 };
            puts_(b, esc);
        }
        else put(b, (const char *)p, 1);
    }
    puts_(b, "\"");
    free(utf8);
}

// keep in sync with InstanceNames.cs
static void instance_names(wchar_t *mutex, wchar_t *pipe, size_t size)
{
    wchar_t profile[128] = L"";
    DWORD n = GetEnvironmentVariableW(PROFILE_VARIABLE, profile, ARRAYSIZE(profile));
    if (n >= ARRAYSIZE(profile)) n = 0;
    wchar_t *start = profile, *end = profile + n;
    while (start < end && (*start == L' ' || *start == L'\t')) start++;
    while (end > start && (end[-1] == L' ' || end[-1] == L'\t')) end--;
    *end = 0;

    wchar_t suffix[130] = L"";
    if (*start) swprintf(suffix, ARRAYSIZE(suffix), L".%s", start);

    DWORD session = 0;
    ProcessIdToSessionId(GetCurrentProcessId(), &session);
    swprintf(mutex, size, L"Local\\PlayerPlus%s", suffix);
    swprintf(pipe, size, L"\\\\.\\pipe\\PlayerPlus.%lu%s", session, suffix);
}

static ULONGLONG now(void)
{
    FILETIME ft;
    GetSystemTimePreciseAsFileTime(&ft);
    return ((ULONGLONG)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
}

static ULONGLONG creation_time(void)
{
    FILETIME created, exited, kernel, user;
    if (!GetProcessTimes(GetCurrentProcess(), &created, &exited, &kernel, &user)) return 0;
    return ((ULONGLONG)created.dwHighDateTime << 32) | created.dwLowDateTime;
}

static Buffer build_request(ULONGLONG started, ULONGLONG entered, BOOL subfolders)
{
    Buffer b = { 0 };
    puts_(&b, "{\"v\":1,\"cmd\":\"open\",\"cwd\":");

    DWORD n = GetCurrentDirectoryW(0, NULL);
    wchar_t *cwd = malloc((n + 1) * sizeof(wchar_t));
    if (!cwd) ExitProcess(3);
    if (!GetCurrentDirectoryW(n + 1, cwd)) cwd[0] = 0;
    put_json_string(&b, cwd);
    free(cwd);

    puts_(&b, ",\"args\":[");
    int argc = 0;
    wchar_t **argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    for (int i = 1; argv && i < argc; i++)
    {
        if (i > 1) puts_(&b, ",");
        put_json_string(&b, argv[i]);
    }
    if (argv) LocalFree(argv);
    if (subfolders) puts_(&b, argc > 1 ? ",\"--subfolders\"" : "\"--subfolders\"");

    char tail[96];
    snprintf(tail, sizeof tail, "],\"t\":%llu,\"t_main\":%llu", started, entered);
    puts_(&b, tail);
    return b;
}

static BOOL send_to_running(const wchar_t *mutex, const wchar_t *pipe_name, Buffer *request)
{
    ULONGLONG until = GetTickCount64() + WAIT_FOR_PIPE_MS;
    for (;;)
    {
        HANDLE pipe = CreateFileW(pipe_name, GENERIC_WRITE, 0, NULL, OPEN_EXISTING, 0, NULL);
        if (pipe != INVALID_HANDLE_VALUE)
        {
            ULONG pid = 0;
            if (GetNamedPipeServerProcessId(pipe, &pid)) AllowSetForegroundWindow(pid);
            char tail[48];
            snprintf(tail, sizeof tail, ",\"t_pipe\":%llu}\n", now());
            puts_(request, tail);
            DWORD written = 0;
            BOOL ok = WriteFile(pipe, request->data, (DWORD)request->len, &written, NULL) && written == request->len;
            CloseHandle(pipe);
            return ok;
        }

        if (GetTickCount64() > until) return FALSE;
        if (GetLastError() == ERROR_PIPE_BUSY)
        {
            WaitNamedPipeW(pipe_name, 100);
            continue;
        }

        // no pipe yet: wait only while the app is starting
        HANDLE m = OpenMutexW(SYNCHRONIZE, FALSE, mutex);
        if (!m) return FALSE;
        CloseHandle(m);
        Sleep(10);
    }
}

static BOOL has_flag(const wchar_t *flag)
{
    int argc = 0;
    wchar_t **argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    BOOL found = FALSE;
    for (int i = 1; argv && i < argc && !found; i++) found = _wcsicmp(argv[i], flag) == 0;
    if (argv) LocalFree(argv);
    return found;
}

static int launch_app(const wchar_t *args, BOOL subfolders)
{
    wchar_t exe[MAX_PATH * 4];
    DWORD n = GetModuleFileNameW(NULL, exe, ARRAYSIZE(exe));
    if (!n || n >= ARRAYSIZE(exe)) return 4;
    wchar_t *slash = wcsrchr(exe, L'\\');
    size_t dir = slash ? (size_t)(slash - exe) + 1 : 0;
    if (dir + wcslen(APP_EXE) >= ARRAYSIZE(exe)) return 4;
    wcscpy_s(exe + dir, ARRAYSIZE(exe) - dir, APP_EXE);

    size_t size = wcslen(exe) + wcslen(args) + 20;
    wchar_t *cmd = malloc(size * sizeof(wchar_t));
    if (!cmd) return 3;
    swprintf(cmd, size, L"\"%s\" %s%s", exe, args, subfolders ? L" --subfolders" : L"");

    STARTUPINFOW si;
    GetStartupInfoW(&si);
    si.cb = sizeof si;
    PROCESS_INFORMATION pi;
    BOOL ok = CreateProcessW(exe, cmd, NULL, NULL, FALSE, 0, NULL, NULL, &si, &pi);
    free(cmd);
    if (!ok)
    {
        MessageBoxW(NULL, L"Could not start " APP_EXE L".", L"Player+", MB_ICONERROR);
        return 5;
    }
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return 0;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR args, int show)
{
    (void)instance;
    (void)previous;
    (void)show;
    ULONGLONG entered = now();
    ULONGLONG started = creation_time();
    // Shift while opening a folder takes its subfolders too
    BOOL subfolders = GetAsyncKeyState(VK_SHIFT) < 0;

    wchar_t mutex[200], pipe[200];
    instance_names(mutex, pipe, ARRAYSIZE(mutex));

    HANDLE running = OpenMutexW(SYNCHRONIZE, FALSE, mutex);
    if (running)
    {
        CloseHandle(running);
        Buffer request = build_request(started, entered, subfolders);
        BOOL sent = send_to_running(mutex, pipe, &request);
        free(request.data);
        if (sent) return 0;
    }
    if (has_flag(L"--exit")) return 0;
    return launch_app(args, subfolders);
}

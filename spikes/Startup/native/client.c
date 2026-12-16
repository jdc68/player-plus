// lower bound for a native second-instance stub: send the path over the pipe and exit
#include <windows.h>
#include <stdio.h>

static double ms(ULONGLONG from, ULONGLONG to) { return (double)(LONGLONG)(to - from) / 10000.0; }

static ULONGLONG now(void)
{
    FILETIME ft;
    GetSystemTimePreciseAsFileTime(&ft);
    return ((ULONGLONG)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
}

int wmain(int argc, wchar_t **argv)
{
    FILETIME created, x, k, u;
    GetProcessTimes(GetCurrentProcess(), &created, &x, &k, &u);
    ULONGLONG createdAt = ((ULONGLONG)created.dwHighDateTime << 32) | created.dwLowDateTime;
    ULONGLONG mainAt = now();

    const wchar_t *file = NULL, *log = NULL;
    for (int i = 1; i < argc; i++)
    {
        if (!wcscmp(argv[i], L"--log") && i + 1 < argc) log = argv[++i];
        else file = argv[i];
    }
    if (!file) return 2;

    wchar_t full[MAX_PATH * 4];
    GetFullPathNameW(file, MAX_PATH * 4, full, NULL);
    char path[MAX_PATH * 12];
    WideCharToMultiByte(CP_UTF8, 0, full, -1, path, sizeof path, NULL, NULL);
    char line[MAX_PATH * 12 + 64];
    int n = snprintf(line, sizeof line, "%llu\topen\t%s\n", createdAt, path);

    HANDLE pipe = INVALID_HANDLE_VALUE;
    for (int i = 0; i < 200 && pipe == INVALID_HANDLE_VALUE; i++)
    {
        pipe = CreateFileW(L"\\\\.\\pipe\\PlayerPlus.Spike.Startup", GENERIC_WRITE, 0, NULL, OPEN_EXISTING, 0, NULL);
        if (pipe == INVALID_HANDLE_VALUE && !WaitNamedPipeW(L"\\\\.\\pipe\\PlayerPlus.Spike.Startup", 10)) Sleep(1);
    }
    if (pipe == INVALID_HANDLE_VALUE) return 1;
    DWORD written;
    WriteFile(pipe, line, n, &written, NULL);
    CloseHandle(pipe);

    if (log)
    {
        FILE *f = _wfopen(log, L"ab");
        if (f)
        {
            fprintf(f, "client\tsent_ms=%.1f\tmain_ms=%.1f\tnative=True\n", ms(createdAt, now()), ms(createdAt, mainAt));
            fclose(f);
        }
    }
    return 0;
}

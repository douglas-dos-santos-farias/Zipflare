// Stands for turbozip-gui.exe: writes down how it was called.
#include <cstdio>
#include <cwchar>
#include <filesystem>

int wmain(int argc, wchar_t** argv)
{
    FILE* record = _wfopen(_wgetenv(L"TURBOZIP_RECORD"), L"a, ccs=UTF-8");
    if (!record)
        return 1;
    fputws(L"call\n", record);
    // The current folder of the program that shows the menu may be on a drive the user wants to remove.
    if (std::filesystem::current_path() != std::filesystem::path(argv[0]).parent_path())
        fputws(L"in another folder\n", record);
    for (int i = 1; i < argc; i++)
        fwprintf(record, L"%s\n", argv[i]);
    if (argc > 2 && (!wcscmp(argv[1], L"--add") || !wcscmp(argv[1], L"--compress")))
    {
        if (FILE* list = _wfopen(argv[2], L"r, ccs=UTF-8"))
        {
            wchar_t line[4096];
            while (fgetws(line, 4096, list))
                fwprintf(record, L"list %s", line);
            fclose(list);
            _wremove(argv[2]);
        }
    }
    fputws(L"end\n", record);
    return fclose(record);
}

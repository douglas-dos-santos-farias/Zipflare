// Asks Windows for the classic context menu of real files, with the DLL registered only for this process: the verb and
// the class are in a private hive, and HKEY_CLASSES_ROOT points to it while the menu is built. The registry of the
// machine is never written.
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <wrl/client.h>
#include <filesystem>
#include <fstream>
#include <cstdio>
#include <string>
#include <vector>

using Microsoft::WRL::ComPtr;
namespace fs = std::filesystem;
using Lines = std::vector<std::wstring>;

static const wchar_t* Class = L"{B9C5E1A7-2F64-4D3B-8E0A-61D7C3F4A925}";
static HKEY hive, verbs;
static fs::path root, record;
static int failures;

static std::wstring Join(const Lines& lines)
{
    std::wstring text;
    for (auto& line : lines)
        text += L"[" + line + L"] ";
    return text;
}

static void Check(const wchar_t* what, const Lines& actual, const Lines& expected)
{
    bool ok = actual == expected;
    failures += !ok;
    wprintf(L"%s: %s\n", ok ? L"ok" : L"FAILED", what);
    if (!ok)
        wprintf(L"  expected %s\n  actual   %s\n", Join(expected).c_str(), Join(actual).c_str());
}

static void Set(const wchar_t* key, const wchar_t* name, const std::wstring& value)
{
    RegSetKeyValueW(hive, key, name, REG_SZ, value.c_str(), static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t)));
}

struct Menu
{
    ComPtr<IContextMenu> context;
    HMENU handle = CreatePopupMenu();
    Lines items;
    std::vector<UINT> ids;

    explicit Menu(const Lines& names)
    {
        std::vector<PIDLIST_ABSOLUTE> full;
        std::vector<PCUITEMID_CHILD> children;
        for (auto& name : names)
        {
            PIDLIST_ABSOLUTE item = nullptr;
            SHParseDisplayName((name[0] == L':' ? name : (root / name).wstring()).c_str(), nullptr, &item, 0, nullptr);
            full.push_back(item);
            children.push_back(ILFindLastID(item));
        }

        ComPtr<IShellFolder> folder;
        SHBindToParent(full[0], IID_PPV_ARGS(&folder), nullptr);
        PIDLIST_ABSOLUTE parent = ILClone(full[0]);
        ILRemoveLastID(parent);
        auto callback = [](IShellFolder*, HWND, IDataObject*, UINT message, WPARAM, LPARAM) -> HRESULT
        { return message == DFM_MERGECONTEXTMENU ? S_OK : E_NOTIMPL; };
        CDefFolderMenu_Create2(parent, nullptr, static_cast<UINT>(children.size()), children.data(), folder.Get(),
            callback, 1, &verbs, &context);

        RegOverridePredefKey(HKEY_CLASSES_ROOT, hive);
        context->QueryContextMenu(handle, 0, 1, 0x7fff, CMF_NORMAL);
        for (int i = 0; i < GetMenuItemCount(handle); i++)
        {
            MENUITEMINFOW item = Item(handle, i);
            if (Text(handle, i) != L"TurboZip" || !item.hSubMenu)
                continue;
            ComPtr<IContextMenu2> menu2;
            if (SUCCEEDED(context.As(&menu2)))
                menu2->HandleMenuMsg(WM_INITMENUPOPUP, reinterpret_cast<WPARAM>(item.hSubMenu), i);
            for (int j = 0; j < GetMenuItemCount(item.hSubMenu); j++)
            {
                items.push_back(Text(item.hSubMenu, j));
                ids.push_back(Item(item.hSubMenu, j).wID);
            }
        }
        if (_wgetenv(L"TURBOZIP_PROBE"))
        {
            CLSID id;
            CLSIDFromString(Class, &id);
            ComPtr<IUnknown> a, b;
            wprintf(L"  SHCo %08lx", SHCoCreateInstance(nullptr, &id, nullptr, IID_PPV_ARGS(&a)));
            wprintf(L" Co %08lx admin %d menu:", CoCreateInstance(id, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&b)), IsUserAnAdmin());
            for (int i = 0; i < GetMenuItemCount(handle); i++)
                wprintf(L" <%s>", Text(handle, i).c_str());
            wprintf(L"\n");
        }
        RegOverridePredefKey(HKEY_CLASSES_ROOT, nullptr);
    }

    static MENUITEMINFOW Item(HMENU menu, int index)
    {
        MENUITEMINFOW item = { sizeof item, MIIM_SUBMENU | MIIM_ID };
        GetMenuItemInfoW(menu, index, TRUE, &item);
        return item;
    }

    static std::wstring Text(HMENU menu, int index)
    {
        wchar_t text[512] = {};
        GetMenuStringW(menu, index, text, 512, MF_BYPOSITION);
        return text;
    }

    // What the window was called with. The name of the list changes every time: it becomes "*".
    Lines Click(size_t index)
    {
        fs::remove(record);
        if (index >= ids.size())
            return { L"no such item" };
        CMINVOKECOMMANDINFO click = { sizeof click };
        click.lpVerb = MAKEINTRESOURCEA(ids[index] - 1);
        click.nShow = SW_SHOWNORMAL;
        RegOverridePredefKey(HKEY_CLASSES_ROOT, hive);
        HRESULT result = context->InvokeCommand(&click);
        RegOverridePredefKey(HKEY_CLASSES_ROOT, nullptr);
        if (FAILED(result))
            return { L"failed" };

        for (int tries = 0; tries < 500; tries++, Sleep(10))
        {
            Lines lines;
            if (FILE* file = _wfopen(record.c_str(), L"r, ccs=UTF-8"))
            {
                wchar_t line[4096];
                while (fgetws(line, 4096, file))
                    lines.push_back(std::wstring(line, wcscspn(line, L"\n")));
                fclose(file);
            }
            if (lines.empty() || lines.back() != L"end")
                continue;
            for (auto& line : lines)
            {
                if (line.find(L"\\turbozip-") != line.npos && line.size() > 5 && line.substr(line.size() - 5) == L".list")
                    line = L"*";
            }
            return lines;
        }
        return { L"the window was not opened" };
    }
};

static std::wstring At(const std::wstring& name) { return (root / name).wstring(); }

static void File(const std::wstring& name) { std::ofstream(root / name) << "x"; }

int wmain(int, wchar_t** argv)
{
    // argv[1]: a new folder. The DLL and the recorder, as turbozip-gui.exe, are next to this program.
    if (FAILED(OleInitialize(nullptr)))
        return 1;
    wchar_t self[MAX_PATH];
    GetModuleFileNameW(nullptr, self, MAX_PATH);
    root = fs::absolute(argv[1]) / L"files";
    record = fs::absolute(argv[1]) / L"record.txt";
    fs::create_directories(root);
    SetEnvironmentVariableW(L"TURBOZIP_RECORD", record.c_str());
    SetEnvironmentVariableW(L"TURBOZIP_LANG", L"pt");

    if (RegLoadAppKeyW((fs::absolute(argv[1]) / L"classes.hiv").c_str(), &hive, KEY_ALL_ACCESS, 0, 0) != ERROR_SUCCESS)
        return 1;
    std::wstring server = std::wstring(L"CLSID\\") + Class + L"\\InprocServer32";
    Set(server.c_str(), nullptr, fs::path(self).parent_path() / L"turbozip-shell.dll");
    Set(server.c_str(), L"ThreadingModel", L"Apartment");
    // The shell looks for the class in the hive, but COM would look in the registry of the machine: hand it the DLL.
    HMODULE dll = LoadLibraryW((fs::path(self).parent_path() / L"turbozip-shell.dll").c_str());
    auto getClass = dll ? reinterpret_cast<LPFNGETCLASSOBJECT>(GetProcAddress(dll, "DllGetClassObject")) : nullptr;
    CLSID id;
    ComPtr<IUnknown> factory;
    DWORD cookie;
    if (!getClass || FAILED(CLSIDFromString(Class, &id)) || FAILED(getClass(id, IID_PPV_ARGS(&factory)))
        || FAILED(CoRegisterClassObject(id, factory.Get(), CLSCTX_INPROC_SERVER, REGCLS_MULTIPLEUSE, &cookie)))
    {
        wprintf(L"FAILED: the DLL does not load\n");
        return 1;
    }
    // The same values as in installer/turbozip.iss.
    Set(L"any\\shell\\TurboZip", L"MUIVerb", L"TurboZip");
    Set(L"any\\shell\\TurboZip", L"ExplorerCommandHandler", Class);
    Set(L"any\\shell\\TurboZip", L"MultiSelectModel", L"Player");
    if (_wgetenv(L"TURBOZIP_PROBE"))
        Set(L"any\\shell\\Probe\\command", nullptr, L"notepad.exe");
    RegOpenKeyExW(hive, L"any", 0, KEY_READ, &verbs);

    const std::wstring add = L"Adicionar ao arquivo...";
    const std::wstring list = L"list ";

    File(L"um.txt");
    Menu one({ L"um.txt" });
    Check(L"a file", one.items, { add, L"Compactar para \"um.zip\"" });
    Check(L"add", one.Click(0), { L"call", L"--add", L"*", list + At(L"um.txt"), L"end" });
    Check(L"compress", one.Click(1), { L"call", L"--compress", L"*", At(L"um.zip"), list + At(L"um.txt"), L"end" });

    fs::create_directories(root / L"fotos.2026");
    Check(L"a folder keeps its whole name", Menu({ L"fotos.2026" }).items, { add, L"Compactar para \"fotos.2026.zip\"" });
    File(L".config");
    Check(L"a name that is all extension", Menu({ L".config" }).items, { add, L"Compactar para \".config.zip\"" });

    Lines many, calls = { L"call", L"--compress", L"*", At(L"ação 00.zip") };
    for (int i = 0; i < 40; i++)
    {
        wchar_t name[32];
        swprintf(name, 32, L"ação %02d.txt", i);
        File(name);
        many.push_back(name);
        calls.push_back(list + At(name));
    }
    calls.push_back(L"end");
    Menu forty(many);
    Check(L"40 files", forty.items, { add, L"Compactar para \"ação 00.zip\"" });
    Check(L"40 files in one call, in order", forty.Click(1), calls);

    File(L"a&b.txt");
    Menu ampersand({ L"a&b.txt" });
    Check(L"an ampersand is shown", ampersand.items, { add, L"Compactar para \"a&&b.zip\"" });
    Check(L"an ampersand is kept", ampersand.Click(1), { L"call", L"--compress", L"*", At(L"a&b.zip"), list + At(L"a&b.txt"), L"end" });

    std::wstring longName = std::wstring(60, L'a') + std::wstring(60, L'b');
    File(longName + L".txt");
    Check(L"a long name is shortened in the middle", Menu({ longName + L".txt" }).items,
        { add, L"Compactar para \"" + std::wstring(24, L'a') + L"\u2026" + std::wstring(11, L'b') + L".zip\"" });

    File(L"x.zip");
    const Lines archive = { L"Abrir", L"Extrair arquivos...", L"Extrair aqui", L"Extrair para \"x\\\"" };
    Menu zip({ L"x.zip" });
    Check(L"an archive", zip.items, archive);
    Check(L"open", zip.Click(0), { L"call", At(L"x.zip"), L"end" });
    Check(L"extract", zip.Click(1), { L"call", L"--extract", At(L"x.zip"), L"end" });
    Check(L"extract here", zip.Click(2), { L"call", L"--extract-here", At(L"x.zip"), L"end" });
    Check(L"extract to", zip.Click(3), { L"call", L"--extract-to", At(L"x.zip"), L"end" });
    File(L"x.zip.002");
    Check(L"a volume", Menu({ L"x.zip.002" }).items, archive);
    File(L"y.txt");
    Check(L"an archive among others", Menu({ L"x.zip", L"y.txt" }).items, { add, L"Compactar para \"x-archive.zip\"" });
    File(L"um.zip");
    Check(L"the output is not an input", Menu({ L"um.txt", L"UM.zip" }).items, { add, L"Compactar para \"um-archive.zip\"" });
    fs::create_directories(root / L"pasta.zip");
    Check(L"a folder named .zip", Menu({ L"pasta.zip" }).items, { add, L"Compactar para \"pasta.zip.zip\"" });

    Check(L"what is not on disk", Menu({ L"::{645FF040-5081-101B-9F08-00AA002F954E}" }).items, {});

    SetEnvironmentVariableW(L"TURBOZIP_LANG", L"en");
    Check(L"English", Menu({ L"um.txt" }).items, { L"Add to archive...", L"Compress to \"um.zip\"" });
    Check(L"English, an archive", Menu({ L"x.zip" }).items, { L"Open", L"Extract files...", L"Extract here", L"Extract to \"x\\\"" });

    // The window missing: an error, and no list left behind.
    auto lists = [] {
        int count = 0;
        for (auto& file : fs::directory_iterator(fs::temp_directory_path(), fs::directory_options::skip_permission_denied))
            count += file.path().extension() == L".list" && file.path().filename().wstring().rfind(L"turbozip-", 0) == 0;
        return std::to_wstring(count);
    };
    fs::path window = fs::path(self).parent_path() / L"turbozip-gui.exe";
    std::wstring before = lists();
    fs::rename(window, window.wstring() + L".away");
    Lines missing = Menu({ L"um.txt" }).Click(0);
    fs::rename(window.wstring() + L".away", window);
    Check(L"no window", { missing.front(), lists() }, { L"failed", before });

    wprintf(failures ? L"%d FAILED\n" : L"all passed\n", failures);
    return failures;
}

// The TurboZip submenu of the Explorer context menu. It runs inside Explorer: it only looks at names, starts
// turbozip-gui.exe, which is in the same folder, and lets no exception out.
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <shobjidl.h>
#include <wrl/client.h>
#include <wrl/implements.h>
#include <atomic>
#include <new>
#include <string>
#include <vector>

#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "user32.lib")

using namespace Microsoft::WRL;

// {B9C5E1A7-2F64-4D3B-8E0A-61D7C3F4A925}, also in installer/turbozip.iss.
static const CLSID MenuClass = { 0xb9c5e1a7, 0x2f64, 0x4d3b, { 0x8e, 0x0a, 0x61, 0xd7, 0xc3, 0xf4, 0xa9, 0x25 } };

static std::atomic<long> objects = 0;

// Explorer may unload the DLL when none is left.
struct Counted
{
    Counted() { ++objects; }
    ~Counted() { --objects; }
    Counted(const Counted&) = delete;
    Counted& operator=(const Counted&) = delete;
};

template <typename F> static HRESULT Guard(F body) noexcept
{
    try { return body(); }
    catch (const std::bad_alloc&) { return E_OUTOFMEMORY; }
    catch (...) { return E_FAIL; }
}

enum class Action { Menu, Add, Compress, Open, Extract, ExtractHere, ExtractTo };

struct Item
{
    std::wstring path;
    bool isFolder;
};

static bool GetItem(IShellItemArray* selection, DWORD index, Item& result)
{
    ComPtr<IShellItem> item;
    if (FAILED(selection->GetItemAt(index, &item)))
        return false;
    LPWSTR path = nullptr;
    if (FAILED(item->GetDisplayName(SIGDN_FILESYSPATH, &path)))
        return false;
    try { result.path = path; }
    catch (...) { CoTaskMemFree(path); throw; }
    CoTaskMemFree(path);

    // Windows calls a .zip a folder too, but one with content of its own.
    SFGAOF attributes = 0;
    item->GetAttributes(SFGAO_FOLDER | SFGAO_STREAM, &attributes);
    result.isFolder = (attributes & (SFGAO_FOLDER | SFGAO_STREAM)) == SFGAO_FOLDER;
    return !result.path.empty();
}

static DWORD CountItems(IShellItemArray* selection)
{
    DWORD count = 0;
    return selection && SUCCEEDED(selection->GetCount(&count)) ? count : 0;
}

static std::vector<Item> GetItems(IShellItemArray* selection)
{
    std::vector<Item> items;
    Item item;
    for (DWORD i = 0, count = CountItems(selection); i < count; i++)
    {
        if (GetItem(selection, i, item))
            items.push_back(item);
    }
    return items;
}

static std::wstring NameOf(const std::wstring& path) { return path.substr(path.find_last_of(L'\\') + 1); }

static bool Same(const std::wstring& a, const std::wstring& b)
{
    return CompareStringOrdinal(a.c_str(), -1, b.c_str(), -1, TRUE) == CSTR_EQUAL;
}

// "x" for x.zip and for x.zip.001, .002...; empty for anything else. The rule of the window (MainViewModel.ArchiveOf).
static std::wstring ArchiveFolder(const Item& item)
{
    if (item.isFolder)
        return {};
    std::wstring name = NameOf(item.path);
    size_t end = name.size();
    while (end > 0 && name[end - 1] >= L'0' && name[end - 1] <= L'9')
        end--;
    if (name.size() - end >= 3 && end > 0 && name[end - 1] == L'.')
        name.resize(end - 1);
    return name.size() > 4 && Same(name.substr(name.size() - 4), L".zip") ? name.substr(0, name.size() - 4) : L"";
}

// The rule of the window (CompressViewModel.Suggest and AddPaths).
static std::wstring OutputFor(const std::vector<Item>& items)
{
    const std::wstring& first = items.front().path;
    std::wstring folder = first.substr(0, first.find_last_of(L'\\') + 1);
    std::wstring name = NameOf(first);
    if (!items.front().isFolder)
    {
        size_t dot = name.find_last_of(L'.');
        if (dot != name.npos && dot > 0)
            name.resize(dot);
    }

    std::wstring output = folder + name + L".zip";
    // ponytail: every selected name is compared each time; keep a set if huge selections make the menu slow.
    for (bool taken = true; taken;)
    {
        taken = false;
        for (auto& item : items)
            taken = taken || Same(item.path, output);
        if (taken)
            output = output.substr(0, output.size() - 4) + L"-archive.zip";
    }
    return output;
}

// As it should look in a menu: at most 40 characters, with the end of the name, and "&" as itself.
static std::wstring Label(std::wstring name)
{
    if (name.size() > 40)
    {
        size_t head = 24, tail = name.size() - 15;
        if (IS_HIGH_SURROGATE(name[head - 1]))
            head--;
        if (IS_LOW_SURROGATE(name[tail]))
            tail++;
        name = name.substr(0, head) + L"\u2026" + name.substr(tail);
    }

    std::wstring label;
    for (wchar_t c : name)
        label.append(c == L'&' ? 2 : 1, c);
    return label;
}

static bool IsPortuguese()
{
#ifdef TURBOZIP_TEST
    wchar_t language[8] = {};
    if (GetEnvironmentVariableW(L"TURBOZIP_LANG", language, 8))
        return !wcscmp(language, L"pt");
#endif
    return PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_PORTUGUESE;
}

static std::wstring TitleOf(Action action, IShellItemArray* selection)
{
    bool pt = IsPortuguese();
    switch (action)
    {
    case Action::Add: return pt ? L"Adicionar ao arquivo..." : L"Add to archive...";
    case Action::Open: return pt ? L"Abrir" : L"Open";
    case Action::Extract: return pt ? L"Extrair arquivos..." : L"Extract files...";
    case Action::ExtractHere: return pt ? L"Extrair aqui" : L"Extract here";
    case Action::Compress:
    {
        auto items = GetItems(selection);
        std::wstring name = items.empty() ? L".zip" : Label(NameOf(OutputFor(items)));
        return (pt ? L"Compactar para \"" : L"Compress to \"") + name + L"\"";
    }
    case Action::ExtractTo:
    {
        Item item;
        std::wstring name = CountItems(selection) && GetItem(selection, 0, item) ? Label(ArchiveFolder(item)) : L"";
        return (pt ? L"Extrair para \"" : L"Extract to \"") + name + L"\\\"";
    }
    default: return L"TurboZip";
    }
}

static std::wstring WindowPath()
{
    HMODULE self = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(&MenuClass), &self);
    std::wstring path(MAX_PATH, L'\0');
    for (DWORD length; (length = GetModuleFileNameW(self, path.data(), static_cast<DWORD>(path.size()))) != 0;)
    {
        if (length < path.size())
        {
            path.resize(length);
            break;
        }
        path.resize(path.size() * 2);
    }
    return path.substr(0, path.find_last_of(L'\\') + 1) + L"turbozip-gui.exe";
}

// One path per line, in UTF-8: a selection may not fit in a command line. The window deletes it.
static HRESULT WriteList(const std::vector<Item>& items, std::wstring& list)
{
    std::wstring text;
    for (auto& item : items)
        text += item.path + L"\n";
    int size = WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), nullptr, 0, nullptr, nullptr);
    std::string bytes(size, '\0');
    WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), bytes.data(), size, nullptr, nullptr);

    wchar_t folder[MAX_PATH + 1], id[40];
    GUID guid;
    if (!GetTempPathW(MAX_PATH + 1, folder))
        return HRESULT_FROM_WIN32(GetLastError());
    HRESULT result = CoCreateGuid(&guid);
    if (FAILED(result))
        return result;
    StringFromGUID2(guid, id, 40);
    list = std::wstring(folder) + L"turbozip-" + std::wstring(id + 1, 36) + L".list";

    HANDLE file = CreateFileW(list.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
        return HRESULT_FROM_WIN32(GetLastError());
    DWORD written = 0;
    result = WriteFile(file, bytes.data(), size, &written, nullptr) ? S_OK : HRESULT_FROM_WIN32(GetLastError());
    CloseHandle(file);
    if (FAILED(result))
        DeleteFileW(list.c_str());
    return result;
}

// A path cannot have quotes, and only that of a drive ends in a backslash: quoting it is enough.
static HRESULT OpenWindow(const std::wstring& arguments)
{
    std::wstring window = WindowPath();
    std::wstring command = L"\"" + window + L"\" " + arguments;
    // Not that of the program showing the menu: it may be on a drive the user wants to remove.
    std::wstring folder = window.substr(0, window.find_last_of(L'\\'));
    STARTUPINFOW start = { sizeof start };
    PROCESS_INFORMATION process = {};
    if (!CreateProcessW(window.c_str(), command.data(), nullptr, nullptr, FALSE, 0, nullptr, folder.c_str(), &start, &process))
        return HRESULT_FROM_WIN32(GetLastError());
    AllowSetForegroundWindow(process.dwProcessId);
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return S_OK;
}

static HRESULT Run(Action action, IShellItemArray* selection)
{
    auto items = GetItems(selection);
    if (items.empty())
        return E_INVALIDARG;

    std::wstring first = L"\"" + items.front().path + L"\"";
    switch (action)
    {
    case Action::Open: return OpenWindow(first);
    case Action::Extract: return OpenWindow(L"--extract " + first);
    case Action::ExtractHere: return OpenWindow(L"--extract-here " + first);
    case Action::ExtractTo: return OpenWindow(L"--extract-to " + first);
    case Action::Add:
    case Action::Compress:
        break;
    default: return E_NOTIMPL;
    }

    std::wstring output = OutputFor(items), list;
    HRESULT result = WriteList(items, list);
    if (FAILED(result))
        return result;
    result = OpenWindow(action == Action::Add
        ? L"--add \"" + list + L"\""
        : L"--compress \"" + list + L"\" \"" + output + L"\"");
    if (FAILED(result))
        DeleteFileW(list.c_str());
    return result;
}

class Command : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand>, Counted
{
public:
    explicit Command(Action action) : _action(action) {}

    IFACEMETHODIMP GetTitle(IShellItemArray* selection, LPWSTR* title) override
    {
        *title = nullptr;
        return Guard([&] { return SHStrDupW(TitleOf(_action, selection).c_str(), title); });
    }

    IFACEMETHODIMP GetIcon(IShellItemArray*, LPWSTR* icon) override
    {
        *icon = nullptr;
        return _action == Action::Menu ? Guard([&] { return SHStrDupW((WindowPath() + L",0").c_str(), icon); }) : E_NOTIMPL;
    }

    IFACEMETHODIMP GetToolTip(IShellItemArray*, LPWSTR* tip) override
    {
        *tip = nullptr;
        return E_NOTIMPL;
    }

    IFACEMETHODIMP GetCanonicalName(GUID* name) override
    {
        *name = GUID_NULL;
        return S_OK;
    }

    // Each entry says for itself whether it suits the selection: the list of entries is asked for without it.
    IFACEMETHODIMP GetState(IShellItemArray* selection, BOOL, EXPCMDSTATE* state) override
    {
        *state = ECS_HIDDEN;
        return Guard([&]
        {
            Item first;
            DWORD count = CountItems(selection);
            if (count == 0 || !GetItem(selection, 0, first))
                return S_OK;
            bool isArchive = count == 1 && !ArchiveFolder(first).empty();
            bool compresses = _action == Action::Add || _action == Action::Compress;
            if (_action == Action::Menu || compresses != isArchive)
                *state = ECS_ENABLED;
            return S_OK;
        });
    }

    IFACEMETHODIMP Invoke(IShellItemArray* selection, IBindCtx*) override
    {
        return Guard([&] { return Run(_action, selection); });
    }

    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override
    {
        *flags = _action == Action::Menu ? ECF_HASSUBCOMMANDS : ECF_DEFAULT;
        return S_OK;
    }

    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** commands) override;

private:
    const Action _action;
};

class Commands : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IEnumExplorerCommand>, Counted
{
public:
    IFACEMETHODIMP Next(ULONG count, IExplorerCommand** commands, ULONG* fetched) override
    {
        static const Action all[] =
            { Action::Add, Action::Compress, Action::Open, Action::Extract, Action::ExtractHere, Action::ExtractTo };
        ULONG done = 0;
        for (; done < count && _next < ARRAYSIZE(all); done++, _next++)
        {
            auto command = Make<Command>(all[_next]);
            if (!command)
                break;
            commands[done] = command.Detach();
        }
        if (fetched)
            *fetched = done;
        return done == count ? S_OK : S_FALSE;
    }

    IFACEMETHODIMP Skip(ULONG count) override
    {
        _next += count;
        return S_OK;
    }

    IFACEMETHODIMP Reset() override
    {
        _next = 0;
        return S_OK;
    }

    IFACEMETHODIMP Clone(IEnumExplorerCommand** copy) override
    {
        *copy = nullptr;
        return E_NOTIMPL;
    }

private:
    size_t _next = 0;
};

IFACEMETHODIMP Command::EnumSubCommands(IEnumExplorerCommand** commands)
{
    *commands = nullptr;
    if (_action != Action::Menu)
        return E_NOTIMPL;
    auto all = Make<Commands>();
    *commands = all.Detach();
    return *commands ? S_OK : E_OUTOFMEMORY;
}

class Factory : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IClassFactory>, Counted
{
public:
    IFACEMETHODIMP CreateInstance(IUnknown* outer, REFIID type, void** object) override
    {
        *object = nullptr;
        if (outer)
            return CLASS_E_NOAGGREGATION;
        auto command = Make<Command>(Action::Menu);
        return command ? command->QueryInterface(type, object) : E_OUTOFMEMORY;
    }

    IFACEMETHODIMP LockServer(BOOL lock) override
    {
        objects += lock ? 1 : -1;
        return S_OK;
    }
};

STDAPI DllGetClassObject(REFCLSID type, REFIID interfaceType, void** object)
{
    *object = nullptr;
    if (type != MenuClass)
        return CLASS_E_CLASSNOTAVAILABLE;
    auto factory = Make<Factory>();
    return factory ? factory->QueryInterface(interfaceType, object) : E_OUTOFMEMORY;
}

STDAPI DllCanUnloadNow() { return objects == 0 ? S_OK : S_FALSE; }

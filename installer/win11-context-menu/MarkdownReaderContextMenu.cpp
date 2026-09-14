#include <windows.h>
#include <shobjidl_core.h>
#include <shlwapi.h>
#include <shellapi.h>
#include <strsafe.h>

#include <new>

namespace
{
    constexpr CLSID CLSID_MarkdownReaderContextMenu =
    { 0x9f390d2d, 0x59cb, 0x4f27, { 0x89, 0x88, 0xb2, 0x6a, 0x66, 0xe8, 0xe9, 0x3e } };

    constexpr wchar_t OpenHereCommandName[] = L"OpenMarkdownReaderHere";
    constexpr wchar_t OpenWithMarkdownReader[] = L"Open with Markdown Reader";
    constexpr wchar_t OpenMarkdownReaderHere[] = L"Open Markdown Reader Here";

    HINSTANCE g_instance = nullptr;
    long g_moduleRefCount = 0;

    void ModuleAddRef()
    {
        InterlockedIncrement(&g_moduleRefCount);
    }

    void ModuleRelease()
    {
        InterlockedDecrement(&g_moduleRefCount);
    }

    HRESULT DuplicateString(PCWSTR value, PWSTR* result)
    {
        if (result == nullptr)
        {
            return E_POINTER;
        }

        *result = nullptr;
        return SHStrDupW(value, result);
    }

    bool CommandIsOpenHere(PCWSTR commandName)
    {
        return commandName != nullptr && CompareStringOrdinal(commandName, -1, OpenHereCommandName, -1, TRUE) == CSTR_EQUAL;
    }

    HRESULT GetModuleDirectory(wchar_t* directory, DWORD cchDirectory)
    {
        if (GetModuleFileNameW(g_instance, directory, cchDirectory) == 0)
        {
            return HRESULT_FROM_WIN32(GetLastError());
        }

        if (!PathRemoveFileSpecW(directory))
        {
            return E_FAIL;
        }

        return S_OK;
    }

    HRESULT GetApplicationPath(wchar_t* appPath, DWORD cchAppPath)
    {
        wchar_t directory[MAX_PATH]{};
        HRESULT hr = GetModuleDirectory(directory, ARRAYSIZE(directory));
        if (FAILED(hr))
        {
            return hr;
        }

        hr = StringCchPrintfW(appPath, cchAppPath, L"%s\\MarkdownReader.exe", directory);
        return hr;
    }

    HRESULT GetSelectedPath(IShellItemArray* items, PWSTR* selectedPath)
    {
        if (selectedPath == nullptr)
        {
            return E_POINTER;
        }

        *selectedPath = nullptr;
        if (items == nullptr)
        {
            return S_FALSE;
        }

        DWORD count = 0;
        HRESULT hr = items->GetCount(&count);
        if (FAILED(hr) || count == 0)
        {
            return FAILED(hr) ? hr : S_FALSE;
        }

        IShellItem* item = nullptr;
        hr = items->GetItemAt(0, &item);
        if (SUCCEEDED(hr))
        {
            hr = item->GetDisplayName(SIGDN_FILESYSPATH, selectedPath);
            item->Release();
        }

        return hr;
    }

    HRESULT LaunchMarkdownReader(IShellItemArray* items)
    {
        wchar_t appPath[MAX_PATH]{};
        HRESULT hr = GetApplicationPath(appPath, ARRAYSIZE(appPath));
        if (FAILED(hr))
        {
            return hr;
        }

        PWSTR selectedPath = nullptr;
        hr = GetSelectedPath(items, &selectedPath);
        if (FAILED(hr))
        {
            return hr;
        }

        HINSTANCE result = ShellExecuteW(nullptr, L"open", appPath, selectedPath, nullptr, SW_SHOWNORMAL);
        if (selectedPath != nullptr)
        {
            CoTaskMemFree(selectedPath);
        }

        auto code = reinterpret_cast<INT_PTR>(result);
        if (code <= 32)
        {
            return HRESULT_FROM_WIN32(static_cast<DWORD>(code));
        }

        return S_OK;
    }

    class MarkdownReaderCommand final : public IExplorerCommand, public IInitializeCommand
    {
    public:
        MarkdownReaderCommand() : refCount_(1)
        {
            ModuleAddRef();
        }

        IFACEMETHODIMP QueryInterface(REFIID iid, void** object) override
        {
            if (object == nullptr)
            {
                return E_POINTER;
            }

            *object = nullptr;
            if (iid == IID_IUnknown || iid == IID_IExplorerCommand)
            {
                *object = static_cast<IExplorerCommand*>(this);
            }
            else if (iid == IID_IInitializeCommand)
            {
                *object = static_cast<IInitializeCommand*>(this);
            }
            else
            {
                return E_NOINTERFACE;
            }

            AddRef();
            return S_OK;
        }

        IFACEMETHODIMP_(ULONG) AddRef() override
        {
            return static_cast<ULONG>(InterlockedIncrement(&refCount_));
        }

        IFACEMETHODIMP_(ULONG) Release() override
        {
            const long refCount = InterlockedDecrement(&refCount_);
            if (refCount == 0)
            {
                delete this;
            }

            return static_cast<ULONG>(refCount);
        }

        IFACEMETHODIMP Initialize(PCWSTR commandName, IPropertyBag*) override
        {
            isOpenHereCommand_ = CommandIsOpenHere(commandName);
            return S_OK;
        }

        IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* name) override
        {
            return DuplicateString(isOpenHereCommand_ ? OpenMarkdownReaderHere : OpenWithMarkdownReader, name);
        }

        IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* icon) override
        {
            wchar_t appPath[MAX_PATH]{};
            HRESULT hr = GetApplicationPath(appPath, ARRAYSIZE(appPath));
            if (FAILED(hr))
            {
                return hr;
            }

            return DuplicateString(appPath, icon);
        }

        IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* tooltip) override
        {
            return DuplicateString(isOpenHereCommand_ ? OpenMarkdownReaderHere : OpenWithMarkdownReader, tooltip);
        }

        IFACEMETHODIMP GetCanonicalName(GUID* commandName) override
        {
            if (commandName == nullptr)
            {
                return E_POINTER;
            }

            *commandName = CLSID_MarkdownReaderContextMenu;
            return S_OK;
        }

        IFACEMETHODIMP GetState(IShellItemArray*, BOOL, EXPCMDSTATE* commandState) override
        {
            if (commandState == nullptr)
            {
                return E_POINTER;
            }

            *commandState = ECS_ENABLED;
            return S_OK;
        }

        IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override
        {
            return LaunchMarkdownReader(items);
        }

        IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override
        {
            if (flags == nullptr)
            {
                return E_POINTER;
            }

            *flags = ECF_DEFAULT;
            return S_OK;
        }

        IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** enumCommands) override
        {
            if (enumCommands == nullptr)
            {
                return E_POINTER;
            }

            *enumCommands = nullptr;
            return E_NOTIMPL;
        }

    private:
        ~MarkdownReaderCommand()
        {
            ModuleRelease();
        }

        long refCount_;
        bool isOpenHereCommand_ = false;
    };

    class ClassFactory final : public IClassFactory
    {
    public:
        ClassFactory() : refCount_(1)
        {
            ModuleAddRef();
        }

        IFACEMETHODIMP QueryInterface(REFIID iid, void** object) override
        {
            if (object == nullptr)
            {
                return E_POINTER;
            }

            *object = nullptr;
            if (iid == IID_IUnknown || iid == IID_IClassFactory)
            {
                *object = static_cast<IClassFactory*>(this);
            }
            else
            {
                return E_NOINTERFACE;
            }

            AddRef();
            return S_OK;
        }

        IFACEMETHODIMP_(ULONG) AddRef() override
        {
            return static_cast<ULONG>(InterlockedIncrement(&refCount_));
        }

        IFACEMETHODIMP_(ULONG) Release() override
        {
            const long refCount = InterlockedDecrement(&refCount_);
            if (refCount == 0)
            {
                delete this;
            }

            return static_cast<ULONG>(refCount);
        }

        IFACEMETHODIMP CreateInstance(IUnknown* outer, REFIID iid, void** object) override
        {
            if (object == nullptr)
            {
                return E_POINTER;
            }

            *object = nullptr;
            if (outer != nullptr)
            {
                return CLASS_E_NOAGGREGATION;
            }

            auto* command = new (std::nothrow) MarkdownReaderCommand();
            if (command == nullptr)
            {
                return E_OUTOFMEMORY;
            }

            HRESULT hr = command->QueryInterface(iid, object);
            command->Release();
            return hr;
        }

        IFACEMETHODIMP LockServer(BOOL lock) override
        {
            if (lock)
            {
                ModuleAddRef();
            }
            else
            {
                ModuleRelease();
            }

            return S_OK;
        }

    private:
        ~ClassFactory()
        {
            ModuleRelease();
        }

        long refCount_;
    };
}

STDAPI DllCanUnloadNow()
{
    return g_moduleRefCount == 0 ? S_OK : S_FALSE;
}

STDAPI DllGetClassObject(REFCLSID classId, REFIID iid, void** object)
{
    if (classId != CLSID_MarkdownReaderContextMenu)
    {
        return CLASS_E_CLASSNOTAVAILABLE;
    }

    auto* factory = new (std::nothrow) ClassFactory();
    if (factory == nullptr)
    {
        return E_OUTOFMEMORY;
    }

    HRESULT hr = factory->QueryInterface(iid, object);
    factory->Release();
    return hr;
}

BOOL APIENTRY DllMain(HINSTANCE instance, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_instance = instance;
        DisableThreadLibraryCalls(instance);
    }

    return TRUE;
}

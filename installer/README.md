# Markdown Reader Installer

This folder contains the Windows MSI installer assets. Use `Build-Installer.ps1`
to build the current installer.

## Build Requirements

- Windows and PowerShell.
- The .NET 10 SDK.
- Visual Studio or Visual Studio Build Tools with the Desktop development with C++
  workload, including MSBuild and the MSVC `v145` toolset used by the context-menu project.
- The Windows SDK with the x64 `makepri.exe`, `makeappx.exe`, and `signtool.exe` tools.

The script restores the repository's WiX .NET tool automatically. Dependency
restoration requires access to the configured NuGet sources unless already cached.

## Build With Script

From the repository root, first build the application in Release configuration,
then run the installer script:

```powershell
dotnet build .\src\MarkdownReader.csproj -c Release
.\installer\Build-Installer.ps1
```

The script builds the native context-menu extension and signed sparse MSIX identity
package, adds them to the app's Release output, scans that folder recursively, and
generates WiX source. It emits:

`installer\Release\MarkdownReaderInstaller.msi`

By default, the script packages files from:

`src\bin\Release\net10.0-windows7.0`

The script requires that output to exist and contain `MarkdownReader.exe`; it does
not build the .NET application itself. The default package requires the .NET 10
Desktop Runtime and Microsoft Edge WebView2 Runtime on the destination computer.

## Installer Settings

These settings describe the installer produced by `Build-Installer.ps1`.

- Product name: `Markdown Reader`
- Publisher: `ICanCode`
- Version: `1.0.0`
- Target platform: `x64`
- Install scope: per-user MSI with app files under the installing user's LocalAppData
- Default install location: `[LocalAppDataFolder]\ICanCode\Markdown Reader`
- Start Menu shortcut: yes
- Desktop shortcut: no
- Explorer context menus: folders, folder backgrounds, drives, `.md`, and `.markdown`
- Windows 11 modern menu support: sparse MSIX identity package plus native `IExplorerCommand` for folders and folder backgrounds
- Windows 11 file support: registers `Markdown Reader` as an `Open with` app for `.md` and `.markdown`
- Upgrade behavior: remove previous versions, including same-version 1.0 rebuilds

The scripted WiX build generates a new MSI product code each time while keeping the
upgrade code stable. This is required for Windows Installer to replace an existing
installation, including a same-version rebuild. Do not add a fixed `ProductCode` to
the generated WiX package.

## Windows 11 Context Menu Note

The MSI includes classic Explorer context-menu verbs, which Windows 11 shows under **Show more options**. It also registers Markdown Reader for the Windows 11 **Open with** flow for `.md` and `.markdown` files.

Top-level custom folder verbs in the compact Windows 11 context menu require a native `IExplorerCommand` shell extension plus package identity. This installer builds a sparse MSIX identity package and signs it with a generated self-signed development certificate. The installer trusts that certificate for the installing user and registers the sparse package after MSI finalization. Registration details are written to:

`%TEMP%\MarkdownReader-Win11ContextMenu.log`

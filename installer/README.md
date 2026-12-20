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
.\installer\Build-Installer.ps1 -Edition Public   # for other computers
.\installer\Build-Installer.ps1 -Edition Local    # for this development computer (default)
```

## Editions

| | `Public` | `Local` |
|---|---|---|
| Output | `installer\Release\MDReader-1.0.9-public.msi` | `installer\Release\MDReader-1.0.9-local.msi` |
| Classic context menus (**Show more options**) and **Open with** | Yes | Yes |
| Compact Windows 11 context menu | No | Yes |
| Certificate or admin prompts on install | None | Self-signed certificate trust |

Use **Public** for any computer other than your own. The compact Windows 11 menu
needs a package signed by the self-signed development certificate described below,
and Windows only accepts it on a computer that trusts that certificate machine-wide.
Elsewhere, installing it shows a certificate security warning and the menu fails to
register.

Both editions share the same upgrade code, so installing one replaces the other.
Pass `-OutputPath` to write the MSI somewhere else.

The script copies the Release output to `installer\obj\stage\<Edition>` and packages
that copy. For the Local edition, it builds the native context-menu extension and
signed sparse MSIX identity package into the staging copy first. The app's own build
output is never modified, so a Public build never includes Local-only files.

By default, the script packages files from:

`src\bin\Release\net10.0-windows7.0`

The script requires that output to exist and contain `MarkdownReader.exe`; it does
not build the .NET application itself. The default package requires the .NET 10
Desktop Runtime and Microsoft Edge WebView2 Runtime on the destination computer.

## Installer Settings

These settings describe the installer produced by `Build-Installer.ps1`.

- Product name: `Markdown Reader`
- Publisher: `ICanCode`
- Version: `1.0.9`
- Target platform: `x64`
- Install scope: per-user MSI with app files under the installing user's LocalAppData
- Default install location: `[LocalAppDataFolder]\ICanCode\Markdown Reader`
- Start Menu shortcut: yes
- Desktop shortcut: no
- Explorer context menus: folders, folder backgrounds, drives, `.md`, `.markdown`, `.mmd`, and `.mermaid`
- Windows 11 modern menu support: sparse MSIX identity package plus native `IExplorerCommand` for folders and folder backgrounds
- Windows 11 file support: registers `Markdown Reader` as an `Open with` app for `.md`, `.markdown`, `.mmd`, and `.mermaid`
- Upgrade behavior: remove previous versions, including same-version 1.0 rebuilds

The scripted WiX build generates a new MSI product code each time while keeping the
upgrade code stable. This is required for Windows Installer to replace an existing
installation, including a same-version rebuild. Do not add a fixed `ProductCode` to
the generated WiX package.

## Windows 11 Context Menu Note

The MSI includes classic Explorer context-menu verbs, which Windows 11 shows under **Show more options**. It also registers Markdown Reader for the Windows 11 **Open with** flow for `.md`, `.markdown`, `.mmd`, and `.mermaid` files.

Top-level custom folder verbs in the compact Windows 11 context menu require a native `IExplorerCommand` shell extension plus package identity. The Local edition builds a sparse MSIX identity package and signs it with a generated self-signed development certificate. The installer trusts that certificate for the installing user and registers the sparse package after MSI finalization. Registration details are written to:

`%TEMP%\MarkdownReader-Win11ContextMenu.log`

Package registration only succeeds where the certificate is trusted in the
`LocalMachine` stores, which `Trust-Win11ContextMenuCertificate.ps1` sets up when run
as administrator. Trust for the current user alone isn't enough. The certificate is
also added as a trusted root, so install the Local edition only on your own computer.

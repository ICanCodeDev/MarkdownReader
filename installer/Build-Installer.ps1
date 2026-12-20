[CmdletBinding()]
param(
    # Local: includes the compact Windows 11 context menu, which needs a self-signed
    #        certificate that only this development machine trusts.
    # Public: for other machines; classic context menus and Open with only, no certificate.
    [ValidateSet('Local', 'Public')]
    [string]$Edition = 'Local',
    [string]$ReleaseOutput = (Join-Path $PSScriptRoot '..\src\bin\Release\net10.0-windows7.0'),
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'

$productVersion = '1.0.11'
$includeWindows11Menu = $Edition -eq 'Local'
if (-not $OutputPath) {
    $OutputPath = Join-Path $PSScriptRoot "Release\MDReader-$productVersion-$($Edition.ToLowerInvariant()).msi"
}

$releaseRoot = (Resolve-Path -LiteralPath $ReleaseOutput).Path
if (-not (Test-Path -LiteralPath (Join-Path $releaseRoot 'MarkdownReader.exe'))) {
    throw "MarkdownReader.exe was not found in release output: $releaseRoot"
}

# Each edition is packaged from its own copy of the release output, so files added for
# the Local edition never leak into a Public installer (or into the app's build output).
$packageRoot = Join-Path $PSScriptRoot "obj\stage\$Edition"
$windows11MenuFilePattern = '^(MarkdownReaderContextMenu\.dll|MarkdownReaderIdentity[^\\]*|[^\\]*-Win11ContextMenu[^\\]*\.ps1|Assets\\(Square44x44Logo|Square150x150Logo|StoreLogo)[^\\]*\.png)$'
if (Test-Path -LiteralPath $packageRoot) {
    Remove-Item -LiteralPath $packageRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $packageRoot | Out-Null
foreach ($sourceFile in Get-ChildItem -LiteralPath $releaseRoot -File -Recurse) {
    $relative = $sourceFile.FullName.Substring($releaseRoot.TrimEnd('\').Length + 1)
    if ($relative -match $windows11MenuFilePattern) { continue }
    $destination = Join-Path $packageRoot $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
    Copy-Item -LiteralPath $sourceFile.FullName -Destination $destination
}

$mainExe = Join-Path $packageRoot 'MarkdownReader.exe'
$iconPath = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\markdown-reader.ico')).Path
$largeIconArtworkPath = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\markdown-reader-art.png')).Path
$smallIconArtworkPath = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\markdown-reader-small-art.png')).Path
$contextMenuProject = Join-Path $PSScriptRoot 'win11-context-menu\MarkdownReaderContextMenu.vcxproj'
$contextMenuDllOutput = Join-Path $PSScriptRoot 'win11-context-menu\x64\Release\MarkdownReaderContextMenu.dll'
$contextMenuDllInstallPath = Join-Path $packageRoot 'MarkdownReaderContextMenu.dll'
$identityPackageName = 'ICanCode.MarkdownReader'
$identityPublisher = 'CN=ICanCode'
$identityPublisherId = 'ztnjh8e10549y'
$identityApplicationId = "$($identityPackageName)_$identityPublisherId!MarkdownReader"
$identityPackageFileName = 'MarkdownReaderIdentity.msix'
$identityCertificateFileName = 'MarkdownReaderIdentity.cer'
$identityPackageInstallPath = Join-Path $packageRoot $identityPackageFileName
$identityCertificateInstallPath = Join-Path $packageRoot $identityCertificateFileName
$identityRootCertificateFileName = 'MarkdownReaderIdentityRoot.cer'
$identityRootCertificateInstallPath = Join-Path $packageRoot $identityRootCertificateFileName
$trustWin11ScriptInstallPath = Join-Path $packageRoot 'Trust-Win11ContextMenuCertificate.ps1'
$registerWin11ScriptInstallPath = Join-Path $packageRoot 'Register-Win11ContextMenu.ps1'
$unregisterWin11ScriptInstallPath = Join-Path $packageRoot 'Unregister-Win11ContextMenu.ps1'
$identityBuildRoot = Join-Path $PSScriptRoot 'obj\identity-package'
$identityCertRoot = Join-Path $PSScriptRoot 'obj\cert'
$identityPfxPath = Join-Path $identityCertRoot 'MarkdownReaderIdentity.pfx'
$identityCerPath = Join-Path $identityCertRoot $identityCertificateFileName
$identityRootCerPath = Join-Path $identityCertRoot 'MarkdownReaderIdentityRoot.cer'
$identityPfxPassword = 'MarkdownReaderDevCert!'

if (-not (Test-Path -LiteralPath $mainExe)) {
    throw "MarkdownReader.exe was not found in release output: $packageRoot"
}

$outputFullPath = [System.IO.Path]::GetFullPath($OutputPath)
$outputDirectory = [System.IO.Path]::GetDirectoryName($outputFullPath)
$objDirectory = Join-Path $PSScriptRoot 'obj'
$generatedWxs = Join-Path $objDirectory 'MarkdownReaderInstaller.generated.wxs'

New-Item -ItemType Directory -Force -Path $outputDirectory, $objDirectory | Out-Null

function Find-VisualStudioBuildTool {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        if ($msbuild -and (Test-Path -LiteralPath $msbuild)) {
            return $msbuild
        }
    }

    throw 'MSBuild.exe was not found. Install Visual Studio with C++ desktop build tools.'
}

function Find-WindowsSdkTool {
    param([Parameter(Mandatory = $true)][string]$ToolName)

    $sdkBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $tool = Get-ChildItem -Path $sdkBin -Recurse -Filter $ToolName -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } |
        Sort-Object FullName -Descending |
        Select-Object -First 1

    if ($null -eq $tool) {
        throw "$ToolName was not found. Install the Windows SDK."
    }

    return $tool.FullName
}

function Get-InstallerId {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Prefix,
        [Parameter(Mandatory = $true)]
        [string]$Value
    )

    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Value.ToUpperInvariant())
    $sha1 = [System.Security.Cryptography.SHA1]::Create()
    try {
        $hash = $sha1.ComputeHash($bytes)
    }
    finally {
        $sha1.Dispose()
    }
    $hex = [System.BitConverter]::ToString($hash).Replace('-', '')
    return "$Prefix$hex"
}

function Get-InstallerGuid {
    param([Parameter(Mandatory = $true)][string]$Value)

    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Value.ToUpperInvariant())
    $sha1 = [System.Security.Cryptography.SHA1]::Create()
    try {
        $hash = $sha1.ComputeHash($bytes)
    }
    finally {
        $sha1.Dispose()
    }

    $guidBytes = New-Object byte[] 16
    [Array]::Copy($hash, $guidBytes, 16)
    return ([System.Guid]::new($guidBytes)).ToString('B').ToUpperInvariant()
}

function ConvertTo-WixXml {
    param([string]$Value)
    return [System.Security.SecurityElement]::Escape($Value)
}

function Get-RelativeFileSystemPath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$BasePath,
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $base = [System.IO.Path]::GetFullPath($BasePath).TrimEnd('\') + '\'
    $target = [System.IO.Path]::GetFullPath($Path)
    $baseUri = [System.Uri]::new($base)
    $targetUri = [System.Uri]::new($target)
    return [System.Uri]::UnescapeDataString($baseUri.MakeRelativeUri($targetUri).ToString()).Replace('/', '\')
}

function Write-IdentityAssets {
    param([string]$AssetsDirectory)

    New-Item -ItemType Directory -Force -Path $AssetsDirectory | Out-Null

    Add-Type -AssemblyName System.Drawing

    function Write-IdentityPng {
        param(
            [Parameter(Mandatory = $true)]
            [System.Drawing.Image]$Source,
            [Parameter(Mandatory = $true)]
            [string]$Path,
            [Parameter(Mandatory = $true)]
            [int]$Size
        )

        $bitmap = [System.Drawing.Bitmap]::new(
            $Size,
            $Size,
            [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        try {
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.Clear([System.Drawing.Color]::Transparent)
                $graphics.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
                $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

                $scale = [Math]::Min($Size / $Source.Width, $Size / $Source.Height)
                $width = [int][Math]::Round($Source.Width * $scale)
                $height = [int][Math]::Round($Source.Height * $scale)
                $x = [int][Math]::Floor(($Size - $width) / 2)
                $y = [int][Math]::Floor(($Size - $height) / 2)
                $graphics.DrawImage(
                    $Source,
                    [System.Drawing.Rectangle]::new($x, $y, $width, $height),
                    0,
                    0,
                    $Source.Width,
                    $Source.Height,
                    [System.Drawing.GraphicsUnit]::Pixel)
            }
            finally {
                $graphics.Dispose()
            }

            $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally {
            $bitmap.Dispose()
        }
    }

    $largeArtwork = [System.Drawing.Image]::FromFile($largeIconArtworkPath)
    $smallArtwork = [System.Drawing.Image]::FromFile($smallIconArtworkPath)
    try {
        Write-IdentityPng -Source $smallArtwork -Path (Join-Path $AssetsDirectory 'Square44x44Logo.png') -Size 44
        Write-IdentityPng -Source $largeArtwork -Path (Join-Path $AssetsDirectory 'Square150x150Logo.png') -Size 150
        Write-IdentityPng -Source $smallArtwork -Path (Join-Path $AssetsDirectory 'StoreLogo.png') -Size 50

        foreach ($variant in @(
            @{ Name = 'Square44x44Logo.scale-200.png'; Source = $smallArtwork; Size = 88 },
            @{ Name = 'Square44x44Logo.scale-400.png'; Source = $smallArtwork; Size = 176 },
            @{ Name = 'Square150x150Logo.scale-200.png'; Source = $largeArtwork; Size = 300 },
            @{ Name = 'Square150x150Logo.scale-400.png'; Source = $largeArtwork; Size = 600 },
            @{ Name = 'StoreLogo.scale-200.png'; Source = $smallArtwork; Size = 100 },
            @{ Name = 'StoreLogo.scale-400.png'; Source = $smallArtwork; Size = 200 }
        )) {
            Write-IdentityPng `
                -Source $variant.Source `
                -Path (Join-Path $AssetsDirectory $variant.Name) `
                -Size $variant.Size
        }

        foreach ($size in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
            foreach ($suffix in @(
                "targetsize-$size",
                "targetsize-$size`_altform-unplated",
                "targetsize-$size`_altform-lightunplated"
            )) {
                Write-IdentityPng `
                    -Source $smallArtwork `
                    -Path (Join-Path $AssetsDirectory "Square44x44Logo.$suffix.png") `
                    -Size $size
            }
        }
    }
    finally {
        $smallArtwork.Dispose()
        $largeArtwork.Dispose()
    }
}

function Ensure-IdentityCertificate {
    New-Item -ItemType Directory -Force -Path $identityCertRoot | Out-Null

    if ((Test-Path -LiteralPath $identityPfxPath) -and
        (Test-Path -LiteralPath $identityCerPath) -and
        (Test-Path -LiteralPath $identityRootCerPath)) {
        $leaf = Get-PfxCertificate -FilePath $identityCerPath
        $root = Get-PfxCertificate -FilePath $identityRootCerPath
        if ($leaf.Subject -eq $identityPublisher -and $root.Subject -like '*Dev Root*') {
            return
        }
    }

    Remove-Item -LiteralPath $identityPfxPath, $identityCerPath, $identityRootCerPath -Force -ErrorAction SilentlyContinue

    $securePassword = ConvertTo-SecureString $identityPfxPassword -AsPlainText -Force
    $rootCert = New-SelfSignedCertificate `
        -Type Custom `
        -Subject 'CN=ICanCode Markdown Reader Dev Root' `
        -CertStoreLocation Cert:\CurrentUser\My `
        -KeyExportPolicy Exportable `
        -KeyUsage CertSign, CRLSign, DigitalSignature `
        -HashAlgorithm SHA256 `
        -TextExtension @('2.5.29.19={critical}{text}ca=TRUE') `
        -NotAfter (Get-Date).AddYears(5)

    $cert = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject $identityPublisher `
        -CertStoreLocation Cert:\CurrentUser\My `
        -KeyExportPolicy Exportable `
        -KeyUsage DigitalSignature `
        -HashAlgorithm SHA256 `
        -Signer $rootCert `
        -NotAfter (Get-Date).AddYears(5)

    Export-PfxCertificate -Cert $cert -FilePath $identityPfxPath -Password $securePassword | Out-Null
    Export-Certificate -Cert $cert -FilePath $identityCerPath | Out-Null
    Export-Certificate -Cert $rootCert -FilePath $identityRootCerPath | Out-Null
}

function Write-IdentityManifest {
    param([string]$ManifestPath)

    $manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:uap10="http://schemas.microsoft.com/appx/manifest/uap/windows10/10"
  xmlns:desktop4="http://schemas.microsoft.com/appx/manifest/desktop/windows10/4"
  xmlns:desktop5="http://schemas.microsoft.com/appx/manifest/desktop/windows10/5"
  xmlns:com="http://schemas.microsoft.com/appx/manifest/com/windows10"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
  IgnorableNamespaces="uap uap10 desktop4 desktop5 com rescap">
  <Identity Name="$identityPackageName" Publisher="$identityPublisher" Version="$productVersion.0" ProcessorArchitecture="neutral" />
  <Properties>
    <DisplayName>Markdown Reader</DisplayName>
    <PublisherDisplayName>ICanCode</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
    <uap10:AllowExternalContent>true</uap10:AllowExternalContent>
  </Properties>
  <Resources>
    <Resource Language="en-us" />
  </Resources>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
    <rescap:Capability Name="unvirtualizedResources" />
  </Capabilities>
  <Applications>
    <Application Id="MarkdownReader" Executable="MarkdownReader.exe" uap10:TrustLevel="mediumIL" uap10:RuntimeBehavior="win32App">
      <uap:VisualElements AppListEntry="none" DisplayName="Markdown Reader" Description="Markdown Reader" BackgroundColor="transparent" Square150x150Logo="Assets\Square150x150Logo.png" Square44x44Logo="Assets\Square44x44Logo.png" />
      <Extensions>
        <com:Extension Category="windows.comServer">
          <com:ComServer>
            <com:SurrogateServer AppId="9F390D2D-59CB-4F27-8988-B26A66E8E93E" DisplayName="Markdown Reader Context Menu">
              <com:Class Id="9F390D2D-59CB-4F27-8988-B26A66E8E93E" Path="MarkdownReaderContextMenu.dll" ThreadingModel="STA" />
            </com:SurrogateServer>
          </com:ComServer>
        </com:Extension>
        <desktop4:Extension Category="windows.fileExplorerContextMenus">
          <desktop4:FileExplorerContextMenus>
            <desktop5:ItemType Type="Directory">
              <desktop5:Verb Id="OpenWithMarkdownReader" Clsid="9F390D2D-59CB-4F27-8988-B26A66E8E93E" />
            </desktop5:ItemType>
            <desktop5:ItemType Type="Directory\Background">
              <desktop5:Verb Id="OpenMarkdownReaderHere" Clsid="9F390D2D-59CB-4F27-8988-B26A66E8E93E" />
            </desktop5:ItemType>
          </desktop4:FileExplorerContextMenus>
        </desktop4:Extension>
      </Extensions>
    </Application>
  </Applications>
</Package>
"@

    [System.IO.File]::WriteAllText($ManifestPath, $manifest, [System.Text.UTF8Encoding]::new($false))
}

function Write-Windows11RegistrationScripts {
    $trustScript = @"
param(
    [Parameter(Mandatory = `$true)]
    [string]`$InstallFolder
)

`$ErrorActionPreference = 'Stop'
`$certificatePath = Join-Path `$InstallFolder '$identityCertificateFileName'
`$rootCertificatePath = Join-Path `$InstallFolder '$identityRootCertificateFileName'

& certutil.exe -addstore -f TrustedPeople `$certificatePath | Out-Null
if (`$LASTEXITCODE -ne 0) {
    throw "Failed to trust Markdown Reader identity certificate in LocalMachine\TrustedPeople."
}

& certutil.exe -addstore -f Root `$rootCertificatePath | Out-Null
if (`$LASTEXITCODE -ne 0) {
    throw "Failed to trust Markdown Reader identity certificate in LocalMachine\Root."
}
"@

    $registerScript = @"
param(
    [Parameter(Mandatory = `$true)]
    [string]`$InstallFolder
)

`$ErrorActionPreference = 'Stop'
`$logPath = Join-Path `$env:TEMP 'MarkdownReader-Win11ContextMenu.log'

function Write-Log {
    param([string]`$Message)
    `$timestamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    Add-Content -LiteralPath `$logPath -Value "[`$timestamp] `$Message"
}

try {
`$InstallFolder = (Resolve-Path -LiteralPath `$InstallFolder).Path.TrimEnd('\')
Write-Log "Registering Windows 11 context menu from `$InstallFolder"
`$packageName = '$identityPackageName'
`$packagePath = Join-Path `$InstallFolder '$identityPackageFileName'
`$certificatePath = Join-Path `$InstallFolder '$identityCertificateFileName'
`$rootCertificatePath = Join-Path `$InstallFolder '$identityRootCertificateFileName'

& certutil.exe -user -addstore -f TrustedPeople `$certificatePath | Out-Null
if (`$LASTEXITCODE -ne 0) {
    throw "Failed to trust Markdown Reader identity certificate in CurrentUser\TrustedPeople."
}

& certutil.exe -user -addstore -f Root `$rootCertificatePath | Out-Null
if (`$LASTEXITCODE -ne 0) {
    throw "Failed to trust Markdown Reader identity certificate in CurrentUser\Root."
}

`$existingPackages = Get-AppxPackage -Name `$packageName -ErrorAction SilentlyContinue
foreach (`$package in `$existingPackages) {
    Write-Log "Removing existing package `$(`$package.PackageFullName)"
    Remove-AppxPackage -Package `$package.PackageFullName -ErrorAction SilentlyContinue
}

`$registered = `$false
for (`$attempt = 1; `$attempt -le 3 -and -not `$registered; `$attempt++) {
    try {
        Write-Log "Add-AppxPackage attempt `$attempt for `$packagePath"
        Add-AppxPackage -Path `$packagePath -ExternalLocation `$InstallFolder -ForceUpdateFromAnyVersion
        `$registered = `$true
        Write-Log 'Windows 11 context menu package registered.'
    }
    catch {
        Write-Log "Add-AppxPackage attempt `$attempt failed: `$(`$_.Exception.Message)"
        if (`$attempt -eq 3) {
            throw
        }

        Start-Sleep -Seconds 2
    }
}
}
catch {
    Write-Log "Registration failed: `$(`$_.Exception.ToString())"
    throw
}
"@

    $unregisterScript = @"
`$ErrorActionPreference = 'Stop'
`$packageName = '$identityPackageName'

`$existingPackages = Get-AppxPackage -Name `$packageName -ErrorAction SilentlyContinue
foreach (`$package in `$existingPackages) {
    Remove-AppxPackage -Package `$package.PackageFullName -ErrorAction SilentlyContinue
}
"@

    [System.IO.File]::WriteAllText($trustWin11ScriptInstallPath, $trustScript, [System.Text.UTF8Encoding]::new($false))
    [System.IO.File]::WriteAllText($registerWin11ScriptInstallPath, $registerScript, [System.Text.UTF8Encoding]::new($false))
    [System.IO.File]::WriteAllText($unregisterWin11ScriptInstallPath, $unregisterScript, [System.Text.UTF8Encoding]::new($false))
}

function Build-Windows11ContextMenuIntegration {
    $msbuild = Find-VisualStudioBuildTool
    & $msbuild $contextMenuProject /p:Configuration=Release /p:Platform=x64 /m
    if ($LASTEXITCODE -ne 0) {
        throw "Context menu DLL build failed with exit code $LASTEXITCODE."
    }

    if (-not (Test-Path -LiteralPath $contextMenuDllOutput)) {
        throw "Context menu DLL was not produced: $contextMenuDllOutput"
    }

    Copy-Item -LiteralPath $contextMenuDllOutput -Destination $contextMenuDllInstallPath -Force
    Remove-Item -LiteralPath (Join-Path $packageRoot 'MarkdownReaderIdentityUnsigned.msix') -Force -ErrorAction SilentlyContinue

    $releaseAssets = Join-Path $packageRoot 'Assets'
    Write-IdentityAssets -AssetsDirectory $releaseAssets

    if (Test-Path -LiteralPath $identityBuildRoot) {
        Remove-Item -LiteralPath $identityBuildRoot -Recurse -Force
    }

    New-Item -ItemType Directory -Force -Path $identityBuildRoot | Out-Null
    Copy-Item -LiteralPath $releaseAssets -Destination (Join-Path $identityBuildRoot 'Assets') -Recurse -Force
    Write-IdentityManifest -ManifestPath (Join-Path $identityBuildRoot 'AppxManifest.xml')
    Ensure-IdentityCertificate

    $makePri = Find-WindowsSdkTool -ToolName 'makepri.exe'
    $makeAppx = Find-WindowsSdkTool -ToolName 'makeappx.exe'
    $signTool = Find-WindowsSdkTool -ToolName 'signtool.exe'
    $priConfig = Join-Path $objDirectory 'identity-priconfig.xml'
    $resourcesPri = Join-Path $identityBuildRoot 'resources.pri'
    $unsignedMsix = Join-Path $objDirectory $identityPackageFileName
    Remove-Item -LiteralPath $priConfig -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $resourcesPri -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $unsignedMsix -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $identityPackageInstallPath -Force -ErrorAction SilentlyContinue

    & $makePri createconfig /cf $priConfig /dq en-US /pv 10.0.0 /o
    if ($LASTEXITCODE -ne 0) {
        throw "MakePri createconfig failed with exit code $LASTEXITCODE."
    }

    & $makePri new /pr $identityBuildRoot /cf $priConfig /mn (Join-Path $identityBuildRoot 'AppxManifest.xml') /of $resourcesPri /o
    if ($LASTEXITCODE -ne 0) {
        throw "MakePri new failed with exit code $LASTEXITCODE."
    }

    & $makeAppx pack /o /d $identityBuildRoot /nv /p $unsignedMsix
    if ($LASTEXITCODE -ne 0) {
        throw "MakeAppx failed with exit code $LASTEXITCODE."
    }

    & $signTool sign /fd SHA256 /a /f $identityPfxPath /p $identityPfxPassword $unsignedMsix
    if ($LASTEXITCODE -ne 0) {
        throw "SignTool failed with exit code $LASTEXITCODE."
    }

    Copy-Item -LiteralPath $unsignedMsix -Destination $identityPackageInstallPath -Force
    Copy-Item -LiteralPath $identityCerPath -Destination $identityCertificateInstallPath -Force
    Copy-Item -LiteralPath $identityRootCerPath -Destination $identityRootCertificateInstallPath -Force
    Write-Windows11RegistrationScripts
}

if ($includeWindows11Menu) {
    Build-Windows11ContextMenuIntegration
}

$directories = Get-ChildItem -LiteralPath $packageRoot -Directory -Recurse | Sort-Object FullName
$files = Get-ChildItem -LiteralPath $packageRoot -File -Recurse | Sort-Object FullName

$directoryIds = @{}
foreach ($directory in $directories) {
    $relativePath = Get-RelativeFileSystemPath -BasePath $packageRoot -Path $directory.FullName
    $directoryIds[$relativePath] = Get-InstallerId -Prefix 'DIR_' -Value $relativePath
}

function Write-DirectoryNodes {
    param(
        [string]$ParentPath,
        [int]$Indent
    )

    $children = $directories | Where-Object {
        $relativePath = Get-RelativeFileSystemPath -BasePath $packageRoot -Path $_.FullName
        $parent = [System.IO.Path]::GetDirectoryName($relativePath)
        if ($null -eq $parent) { $parent = '' }
        $parent -eq $ParentPath
    } | Sort-Object Name

    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($child in $children) {
        $relativePath = Get-RelativeFileSystemPath -BasePath $packageRoot -Path $child.FullName
        $id = $directoryIds[$relativePath]
        $name = ConvertTo-WixXml $child.Name
        $spaces = ' ' * $Indent
        $lines.Add("$spaces<Directory Id=`"$id`" Name=`"$name`">")
        $nested = Write-DirectoryNodes -ParentPath $relativePath -Indent ($Indent + 2)
        foreach ($line in $nested) {
            $lines.Add($line)
        }
        $lines.Add("$spaces</Directory>")
    }

    return $lines
}

$directoryXml = Write-DirectoryNodes -ParentPath '' -Indent 8
$componentXml = New-Object System.Collections.Generic.List[string]
$removeFolderXml = New-Object System.Collections.Generic.List[string]

foreach ($file in $files) {
    $relativePath = Get-RelativeFileSystemPath -BasePath $packageRoot -Path $file.FullName
    $relativeDirectory = [System.IO.Path]::GetDirectoryName($relativePath)
    if ($null -eq $relativeDirectory -or $relativeDirectory -eq '') {
        $directoryId = 'INSTALLFOLDER'
    }
    else {
        $directoryId = $directoryIds[$relativeDirectory]
    }

    $componentId = Get-InstallerId -Prefix 'CMP_' -Value $relativePath
    $componentGuid = Get-InstallerGuid -Value "AppFile:$relativePath"
    $fileId = Get-InstallerId -Prefix 'FIL_' -Value $relativePath
    $source = ConvertTo-WixXml $file.FullName
    $name = ConvertTo-WixXml $file.Name
    $registryName = ConvertTo-WixXml $componentId

    $componentXml.Add("      <Component Id=`"$componentId`" Directory=`"$directoryId`" Guid=`"$componentGuid`">")
    $componentXml.Add("        <RegistryValue Root=`"HKCU`" Key=`"Software\ICanCode\Markdown Reader\InstalledFiles`" Name=`"$registryName`" Type=`"string`" Value=`"[#$fileId]`" KeyPath=`"yes`" />")
    $componentXml.Add("        <File Id=`"$fileId`" Source=`"$source`" Name=`"$name`" />")
    $componentXml.Add('      </Component>')
}

foreach ($directory in ($directories | Sort-Object FullName -Descending)) {
    $relativePath = Get-RelativeFileSystemPath -BasePath $packageRoot -Path $directory.FullName
    $directoryId = $directoryIds[$relativePath]
    $removeFolderId = Get-InstallerId -Prefix 'RMF_' -Value $relativePath
    $removeFolderXml.Add("        <RemoveFolder Id=`"$removeFolderId`" Directory=`"$directoryId`" On=`"uninstall`" />")
}

$removeFolderXml.Add('        <RemoveFolder Id="RemoveInstallFolder" Directory="INSTALLFOLDER" On="uninstall" />')
$removeFolderXml.Add('        <RemoveFolder Id="RemoveCompanyFolder" Directory="CompanyFolder" On="uninstall" />')

$iconXml = ConvertTo-WixXml $iconPath
$wxsLines = New-Object System.Collections.Generic.List[string]
$wxsLines.Add('<?xml version="1.0" encoding="utf-8"?>')
$wxsLines.Add('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">')
$wxsLines.Add("  <Package Name=`"Markdown Reader`" Manufacturer=`"ICanCode`" Version=`"$productVersion`" UpgradeCode=`"{4B60B70C-5072-44E3-A336-53A5741CD5F3}`" Scope=`"perUser`">")
$wxsLines.Add('    <MajorUpgrade AllowSameVersionUpgrades="yes" DowngradeErrorMessage="A newer version of Markdown Reader is already installed." />')
$wxsLines.Add('    <MediaTemplate EmbedCab="yes" />')
$wxsLines.Add("    <Icon Id=`"MarkdownReaderIcon.ico`" SourceFile=`"$iconXml`" />")
$wxsLines.Add('    <Property Id="ARPPRODUCTICON" Value="MarkdownReaderIcon.ico" />')
$wxsLines.Add('    <StandardDirectory Id="LocalAppDataFolder">')
$wxsLines.Add('      <Directory Id="CompanyFolder" Name="ICanCode">')
$wxsLines.Add('        <Directory Id="INSTALLFOLDER" Name="Markdown Reader">')
foreach ($line in $directoryXml) {
    $wxsLines.Add($line)
}
$wxsLines.Add('        </Directory>')
$wxsLines.Add('      </Directory>')
$wxsLines.Add('    </StandardDirectory>')
$wxsLines.Add('    <StandardDirectory Id="ProgramMenuFolder">')
$wxsLines.Add('      <Component Id="StartMenuShortcut" Guid="{D7B42478-4EA2-48D8-8A8D-BF57E7E9C967}">')
$wxsLines.Add('        <Shortcut Id="ApplicationStartMenuShortcut" Name="Markdown Reader" Description="Markdown Reader" Target="[INSTALLFOLDER]MarkdownReader.exe" WorkingDirectory="INSTALLFOLDER" Icon="MarkdownReaderIcon.ico" IconIndex="0">')
if ($includeWindows11Menu) {
    $wxsLines.Add("          <ShortcutProperty Key=`"System.AppUserModel.ID`" Value=`"$identityApplicationId`" />")
}
$wxsLines.Add('        </Shortcut>')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\ICanCode\Markdown Reader" Name="Installed" Type="integer" Value="1" KeyPath="yes" />')
$wxsLines.Add('      </Component>')
$wxsLines.Add('    </StandardDirectory>')
$wxsLines.Add('    <DirectoryRef Id="INSTALLFOLDER">')
$wxsLines.Add('      <Component Id="MarkdownFileAssociations" Guid="{C1B27D54-E35F-41A4-9230-9AC7258FE37D}">')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Applications\MarkdownReader.exe" Name="FriendlyAppName" Type="string" Value="Markdown Reader" KeyPath="yes" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Applications\MarkdownReader.exe\shell\open\command" Type="string" Value="&quot;[INSTALLFOLDER]MarkdownReader.exe&quot; &quot;%1&quot;" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Applications\MarkdownReader.exe\SupportedTypes" Name=".md" Type="string" Value="" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Applications\MarkdownReader.exe\SupportedTypes" Name=".markdown" Type="string" Value="" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\MarkdownReader.md" Type="string" Value="Markdown Document" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\MarkdownReader.md\DefaultIcon" Type="string" Value="[INSTALLFOLDER]MarkdownReader.exe,0" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\MarkdownReader.md\shell\open\command" Type="string" Value="&quot;[INSTALLFOLDER]MarkdownReader.exe&quot; &quot;%1&quot;" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\.md\OpenWithProgids" Name="MarkdownReader.md" Type="string" Value="" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\.markdown\OpenWithProgids" Name="MarkdownReader.md" Type="string" Value="" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Applications\MarkdownReader.exe\SupportedTypes" Name=".mmd" Type="string" Value="" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Applications\MarkdownReader.exe\SupportedTypes" Name=".mermaid" Type="string" Value="" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\MarkdownReader.mmd" Type="string" Value="Mermaid Diagram" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\MarkdownReader.mmd\DefaultIcon" Type="string" Value="[INSTALLFOLDER]MarkdownReader.exe,0" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\MarkdownReader.mmd\shell\open\command" Type="string" Value="&quot;[INSTALLFOLDER]MarkdownReader.exe&quot; &quot;%1&quot;" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\.mmd\OpenWithProgids" Name="MarkdownReader.mmd" Type="string" Value="" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\.mermaid\OpenWithProgids" Name="MarkdownReader.mmd" Type="string" Value="" />')
$wxsLines.Add('      </Component>')
$wxsLines.Add('      <Component Id="ExplorerContextMenus" Guid="{E3E55241-79EB-46B2-96BD-A352DF809188}">')
$wxsLines.Add('        <RemoveRegistryKey Root="HKCU" Key="Software\Classes\Directory\shell\MarkdownReader" Action="removeOnUninstall" />')
$wxsLines.Add('        <RemoveRegistryKey Root="HKCU" Key="Software\Classes\Directory\Background\shell\MarkdownReader" Action="removeOnUninstall" />')
$wxsLines.Add('        <RemoveRegistryKey Root="HKCU" Key="Software\Classes\Drive\shell\MarkdownReader" Action="removeOnUninstall" />')
$wxsLines.Add('        <RemoveRegistryKey Root="HKCU" Key="Software\Classes\SystemFileAssociations\.md\shell\MarkdownReader" Action="removeOnUninstall" />')
$wxsLines.Add('        <RemoveRegistryKey Root="HKCU" Key="Software\Classes\SystemFileAssociations\.markdown\shell\MarkdownReader" Action="removeOnUninstall" />')
$wxsLines.Add('        <RemoveRegistryKey Root="HKCU" Key="Software\Classes\SystemFileAssociations\.mmd\shell\MarkdownReader" Action="removeOnUninstall" />')
$wxsLines.Add('        <RemoveRegistryKey Root="HKCU" Key="Software\Classes\SystemFileAssociations\.mermaid\shell\MarkdownReader" Action="removeOnUninstall" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Directory\shell\MarkdownReader" Name="MUIVerb" Type="string" Value="Open with Markdown Reader" KeyPath="yes" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Directory\shell\MarkdownReader" Name="Icon" Type="string" Value="[INSTALLFOLDER]MarkdownReader.exe" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Directory\shell\MarkdownReader\command" Type="string" Value="&quot;[INSTALLFOLDER]MarkdownReader.exe&quot; &quot;%1&quot;" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Directory\Background\shell\MarkdownReader" Name="MUIVerb" Type="string" Value="Open Markdown Reader Here" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Directory\Background\shell\MarkdownReader" Name="Icon" Type="string" Value="[INSTALLFOLDER]MarkdownReader.exe" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Directory\Background\shell\MarkdownReader\command" Type="string" Value="&quot;[INSTALLFOLDER]MarkdownReader.exe&quot; &quot;%V&quot;" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Drive\shell\MarkdownReader" Name="MUIVerb" Type="string" Value="Open with Markdown Reader" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Drive\shell\MarkdownReader" Name="Icon" Type="string" Value="[INSTALLFOLDER]MarkdownReader.exe" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\Drive\shell\MarkdownReader\command" Type="string" Value="&quot;[INSTALLFOLDER]MarkdownReader.exe&quot; &quot;%1&quot;" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\SystemFileAssociations\.md\shell\MarkdownReader" Name="MUIVerb" Type="string" Value="Open with Markdown Reader" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\SystemFileAssociations\.md\shell\MarkdownReader" Name="Icon" Type="string" Value="[INSTALLFOLDER]MarkdownReader.exe" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\SystemFileAssociations\.md\shell\MarkdownReader\command" Type="string" Value="&quot;[INSTALLFOLDER]MarkdownReader.exe&quot; &quot;%1&quot;" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\SystemFileAssociations\.markdown\shell\MarkdownReader" Name="MUIVerb" Type="string" Value="Open with Markdown Reader" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\SystemFileAssociations\.markdown\shell\MarkdownReader" Name="Icon" Type="string" Value="[INSTALLFOLDER]MarkdownReader.exe" />')
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\Classes\SystemFileAssociations\.markdown\shell\MarkdownReader\command" Type="string" Value="&quot;[INSTALLFOLDER]MarkdownReader.exe&quot; &quot;%1&quot;" />')
foreach ($mermaidExtension in '.mmd', '.mermaid') {
    $wxsLines.Add("        <RegistryValue Root=`"HKCU`" Key=`"Software\Classes\SystemFileAssociations\$mermaidExtension\shell\MarkdownReader`" Name=`"MUIVerb`" Type=`"string`" Value=`"Open with Markdown Reader`" />")
    $wxsLines.Add("        <RegistryValue Root=`"HKCU`" Key=`"Software\Classes\SystemFileAssociations\$mermaidExtension\shell\MarkdownReader`" Name=`"Icon`" Type=`"string`" Value=`"[INSTALLFOLDER]MarkdownReader.exe`" />")
    $wxsLines.Add("        <RegistryValue Root=`"HKCU`" Key=`"Software\Classes\SystemFileAssociations\$mermaidExtension\shell\MarkdownReader\command`" Type=`"string`" Value=`"&quot;[INSTALLFOLDER]MarkdownReader.exe&quot; &quot;%1&quot;`" />")
}
$wxsLines.Add('      </Component>')
$wxsLines.Add('      <Component Id="InstallDirectoryCleanup" Guid="{34022A07-9465-4338-8B66-620CC507E5ED}">')
foreach ($line in $removeFolderXml) {
    $wxsLines.Add($line)
}
$wxsLines.Add('        <RegistryValue Root="HKCU" Key="Software\ICanCode\Markdown Reader" Name="InstallDirectoryCleanup" Type="integer" Value="1" KeyPath="yes" />')
$wxsLines.Add('      </Component>')
$wxsLines.Add('    </DirectoryRef>')
if ($includeWindows11Menu) {
    $wxsLines.Add('    <CustomAction Id="RegisterWin11ContextMenu" Directory="INSTALLFOLDER" Return="ignore" ExeCommand="powershell.exe -NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File &quot;[INSTALLFOLDER]Register-Win11ContextMenu.ps1&quot; -InstallFolder &quot;[INSTALLFOLDER].&quot;" />')
    $wxsLines.Add('    <CustomAction Id="UnregisterWin11ContextMenu" Directory="INSTALLFOLDER" Execute="deferred" Impersonate="yes" Return="ignore" ExeCommand="powershell.exe -NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File &quot;[INSTALLFOLDER]Unregister-Win11ContextMenu.ps1&quot;" />')
    $wxsLines.Add('    <InstallExecuteSequence>')
    $wxsLines.Add('      <Custom Action="RegisterWin11ContextMenu" After="InstallFinalize" Condition="NOT REMOVE" />')
    $wxsLines.Add('      <Custom Action="UnregisterWin11ContextMenu" Before="RemoveFiles" Condition="REMOVE=&quot;ALL&quot;" />')
    $wxsLines.Add('    </InstallExecuteSequence>')
}
$wxsLines.Add('    <Feature Id="MainFeature" Title="Markdown Reader" Level="1">')
$wxsLines.Add('      <ComponentGroupRef Id="AppFiles" />')
$wxsLines.Add('      <ComponentRef Id="StartMenuShortcut" />')
$wxsLines.Add('      <ComponentRef Id="MarkdownFileAssociations" />')
$wxsLines.Add('      <ComponentRef Id="ExplorerContextMenus" />')
$wxsLines.Add('      <ComponentRef Id="InstallDirectoryCleanup" />')
$wxsLines.Add('    </Feature>')
$wxsLines.Add('  </Package>')
$wxsLines.Add('  <Fragment>')
$wxsLines.Add('    <ComponentGroup Id="AppFiles">')
foreach ($line in $componentXml) {
    $wxsLines.Add($line)
}
$wxsLines.Add('    </ComponentGroup>')
$wxsLines.Add('  </Fragment>')
$wxsLines.Add('</Wix>')

[System.IO.File]::WriteAllLines($generatedWxs, $wxsLines, [System.Text.UTF8Encoding]::new($false))

Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet tool restore failed with exit code $LASTEXITCODE."
    }

    dotnet wix build $generatedWxs -arch x64 -out $outputFullPath
    if ($LASTEXITCODE -ne 0) {
        throw "WiX build failed with exit code $LASTEXITCODE."
    }
}
finally {
    Pop-Location
}

Write-Host "Created $Edition MSI: $outputFullPath"

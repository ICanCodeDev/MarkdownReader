param(
    [string]$AppPath
)

$ErrorActionPreference = "Stop"

function Resolve-AppPath {
    param([string]$Candidate)

    if ($Candidate -and (Test-Path -LiteralPath $Candidate -PathType Leaf)) {
        return (Resolve-Path -LiteralPath $Candidate).Path
    }

    $repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
    $paths = @(
        (Join-Path $repoRoot "artifacts\MarkdownReader\MarkdownReader.exe"),
        (Join-Path $repoRoot "src\bin\Release\net10.0-windows7.0\win-x64\MarkdownReader.exe"),
        (Join-Path $repoRoot "src\bin\Release\net10.0-windows7.0\MarkdownReader.exe"),
        (Join-Path $repoRoot "src\bin\Release\net8.0-windows\win-x64\MarkdownReader.exe"),
        (Join-Path $repoRoot "src\bin\Release\net8.0-windows\MarkdownReader.exe"),
        (Join-Path $repoRoot "src\bin\Debug\net10.0-windows7.0\MarkdownReader.exe"),
        (Join-Path $repoRoot "src\bin\Debug\net8.0-windows\MarkdownReader.exe")
    )

    foreach ($path in $paths) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            return (Resolve-Path -LiteralPath $path).Path
        }
    }

    throw "Could not find MarkdownReader.exe. Run scripts\Publish.ps1 or pass -AppPath."
}

function Set-Menu {
    param(
        [string]$SubKey,
        [string]$Label,
        [string]$Placeholder,
        [string]$ResolvedAppPath
    )

    $baseKey = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("Software\Classes\$SubKey")
    $baseKey.SetValue("MUIVerb", $Label)
    $baseKey.SetValue("Icon", $ResolvedAppPath)

    $commandKey = $baseKey.CreateSubKey("command")
    $commandKey.SetValue("", ('"{0}" "{1}"' -f $ResolvedAppPath, $Placeholder))
    $commandKey.Dispose()
    $baseKey.Dispose()
}

$resolvedAppPath = Resolve-AppPath $AppPath

Set-Menu -SubKey "Directory\shell\MarkdownReader" -Label "Open with Markdown Reader" -Placeholder "%1" -ResolvedAppPath $resolvedAppPath
Set-Menu -SubKey "Directory\Background\shell\MarkdownReader" -Label "Open Markdown Reader Here" -Placeholder "%V" -ResolvedAppPath $resolvedAppPath
Set-Menu -SubKey "Drive\shell\MarkdownReader" -Label "Open with Markdown Reader" -Placeholder "%1" -ResolvedAppPath $resolvedAppPath
Set-Menu -SubKey "SystemFileAssociations\.md\shell\MarkdownReader" -Label "Open with Markdown Reader" -Placeholder "%1" -ResolvedAppPath $resolvedAppPath
Set-Menu -SubKey "SystemFileAssociations\.markdown\shell\MarkdownReader" -Label "Open with Markdown Reader" -Placeholder "%1" -ResolvedAppPath $resolvedAppPath
Set-Menu -SubKey "SystemFileAssociations\.mmd\shell\MarkdownReader" -Label "Open with Markdown Reader" -Placeholder "%1" -ResolvedAppPath $resolvedAppPath
Set-Menu -SubKey "SystemFileAssociations\.mermaid\shell\MarkdownReader" -Label "Open with Markdown Reader" -Placeholder "%1" -ResolvedAppPath $resolvedAppPath

Write-Host "Installed Explorer menu entries for $resolvedAppPath"

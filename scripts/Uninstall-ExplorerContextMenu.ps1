$ErrorActionPreference = "Stop"

$keys = @(
    "HKCU:\Software\Classes\Directory\shell\MarkdownReader",
    "HKCU:\Software\Classes\Directory\Background\shell\MarkdownReader",
    "HKCU:\Software\Classes\Drive\shell\MarkdownReader",
    "HKCU:\Software\Classes\SystemFileAssociations\.md\shell\MarkdownReader",
    "HKCU:\Software\Classes\SystemFileAssociations\.markdown\shell\MarkdownReader",
    "HKCU:\Software\Classes\SystemFileAssociations\.mmd\shell\MarkdownReader",
    "HKCU:\Software\Classes\SystemFileAssociations\.mermaid\shell\MarkdownReader"
)

foreach ($key in $keys) {
    if (Test-Path -LiteralPath $key) {
        Remove-Item -LiteralPath $key -Recurse -Force
    }
}

Write-Host "Removed Markdown Reader Explorer menu entries"

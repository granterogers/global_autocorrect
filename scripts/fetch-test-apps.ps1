#requires -Version 7
<#
.SYNOPSIS
  D196: fetches the installers of the apps the sandbox tests type into (Firefox, VS Code, Notepad++, Obsidian, OBS,
  LibreOffice), once, into the cache outside the repo (11.4), so Windows Sandbox (no network) can install them.

.DESCRIPTION
  Each comes from its publisher's own download (Mozilla, Microsoft, the Notepad++, Obsidian and OBS GitHub releases, The
  Document Foundation) and is kept only if its Windows code signature is valid and from that publisher; otherwise it is
  deleted. Already-fetched installers are checked again and reused. Approved by the user on 2026-12-01.

.EXAMPLE
  pwsh ./scripts/fetch-test-apps.ps1            # all six
  pwsh ./scripts/fetch-test-apps.ps1 -Only firefox,vscode
#>
param([string[]]$Only = @())
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$cache = Join-Path $env:LOCALAPPDATA 'GlobalAutocorrect\cache\apps'
New-Item -ItemType Directory -Force $cache | Out-Null

function Get-GitHubAsset([string]$repo, [string]$pattern) {
    $headers = @{ 'User-Agent' = 'GlobalAutocorrect-tests' }
    if ($env:GH_TOKEN) { $headers.Authorization = "Bearer $env:GH_TOKEN" }   # D213: on GitHub's runners (shared addresses, anonymous limit)
    $rel = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest" -Headers $headers
    $asset = $rel.assets | Where-Object name -match $pattern | Select-Object -First 1
    if (-not $asset) { throw "No asset matching $pattern in $repo $($rel.tag_name)" }
    [pscustomobject]@{ Url = $asset.browser_download_url; File = $asset.name }
}

function Get-LibreOffice {
    $list = (Invoke-WebRequest 'https://download.documentfoundation.org/libreoffice/stable/' -UseBasicParsing).Links.href |
        Where-Object { $_ -match '^\d+\.\d+\.\d+/$' } | ForEach-Object { [version]($_.TrimEnd('/')) } | Sort-Object -Descending
    $v = $list[0]
    $file = "LibreOffice_${v}_Win_x86-64.msi"
    [pscustomobject]@{ Url = "https://download.documentfoundation.org/libreoffice/stable/$v/win/x86_64/$file"; File = $file }
}

# name, where to find it, the signer its certificate must name
$apps = [ordered]@{
    firefox     = @{ Find = { [pscustomobject]@{ Url = 'https://download.mozilla.org/?product=firefox-msi-latest-ssl&os=win64&lang=en-GB'; File = 'Firefox.msi' } }; Signer = 'Mozilla Corporation' }
    vscode      = @{ Find = { [pscustomobject]@{ Url = 'https://update.code.visualstudio.com/latest/win32-x64/stable'; File = 'VSCodeSetup-x64.exe' } }; Signer = 'Microsoft Corporation' }
    notepadpp   = @{ Find = { Get-GitHubAsset 'notepad-plus-plus/notepad-plus-plus' '^npp\.[\d.]+\.Installer\.x64\.exe$' }; Signer = 'Notepad++' }
    obsidian    = @{ Find = { Get-GitHubAsset 'obsidianmd/obsidian-releases' '^Obsidian-[\d.]+\.exe$' }; Signer = 'Dynalist' }
    obs         = @{ Find = { Get-GitHubAsset 'obsproject/obs-studio' 'Windows.*x64.*Installer\.exe$|Full-Installer-x64\.exe$' }; Signer = 'OBS' }
    libreoffice = @{ Find = { Get-LibreOffice }; Signer = 'The Document Foundation' }
}

$manifest = @{}
foreach ($name in $apps.Keys) {
    if ($Only.Count -and $name -notin $Only) { continue }
    $a = $apps[$name]
    $dir = Join-Path $cache $name
    New-Item -ItemType Directory -Force $dir | Out-Null
    Get-ChildItem $dir -Filter *.part | Remove-Item -Force
    $existing = Get-ChildItem $dir -File | Where-Object Extension -in '.exe', '.msi' | Select-Object -First 1
    if (-not $existing) {
        $src = & $a.Find
        $path = Join-Path $dir $src.File
        Write-Host "  $name`: fetching $($src.File) from $(([uri]$src.Url).Host)"
        # Into a .part file first: a download cut off half way is never taken for the installer.
        Invoke-WebRequest $src.Url -OutFile "$path.part" -UseBasicParsing -MaximumRetryCount 3 -RetryIntervalSec 10
        Move-Item "$path.part" $path -Force
        $existing = Get-Item $path
    }
    $sig = Get-AuthenticodeSignature $existing.FullName
    $subject = $sig.SignerCertificate.Subject
    if ($sig.Status -ne 'Valid' -or $subject -notmatch [regex]::Escape($a.Signer)) {
        Remove-Item $existing.FullName -Force
        throw "$name`: signature $($sig.Status), signer '$subject' (expected '$($a.Signer)'): deleted"
    }
    $mb = [math]::Round($existing.Length / 1MB, 1)
    Write-Host "  $name`: $($existing.Name), $mb MB, signed by $(($subject -split ',')[0])"
    $manifest[$name] = $existing.Name
}
$manifest | ConvertTo-Json | Set-Content (Join-Path $cache 'apps.json') -Encoding utf8
Write-Host "Installers in $cache"

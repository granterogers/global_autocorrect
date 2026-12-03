# D198: runs inside Windows Sandbox (Windows PowerShell 5.1) before the app tests. Installs the apps the tests type into
# from the installers fetch-test-apps.ps1 cached (copied to C:\ga\apps; the sandbox has no network), silently, and sets
# each up so it opens straight onto a blank document: no first-run pages, no update checks, no telemetry.
# D213: also on a GitHub runner (e2e.yml "apps"), straight from fetch-test-apps.ps1's cache: -From and -Log say where.
param([string]$Apps = '', [string]$From = 'C:\ga\apps', [string]$Log = 'C:\ga\out\apps.log')
$ErrorActionPreference = 'Continue'
$log = $Log
$want = $Apps -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }
function Installer($name) { Get-ChildItem (Join-Path $From $name) -File -ErrorAction SilentlyContinue | Where-Object Extension -in '.exe', '.msi' | Select-Object -First 1 }
function Run($file, $arguments) { $p = Start-Process $file -ArgumentList $arguments -Wait -PassThru;   # not $args: PowerShell's own
    "  exit $($p.ExitCode)" | Add-Content $log }

foreach ($name in $want) {
    $i = Installer $name
    if (-not $i) { "$name`: no installer" | Add-Content $log; continue }
    "$name`: installing $($i.Name)" | Add-Content $log
    switch ($name) {
        'firefox' {
            # D213: no taskbar pin: on its first start Firefox asked Windows to pin it, and that box took the keys (GitHub run).
            Run 'msiexec.exe' "/i `"$($i.FullName)`" /qn /norestart TASKBAR_SHORTCUT=false DESKTOP_SHORTCUT=false INSTALL_MAINTENANCE_SERVICE=false"
            # Enterprise policies: no first-run or "make default" pages, no updates, no telemetry.
            $dist = 'C:\Program Files\Mozilla Firefox\distribution'
            New-Item -ItemType Directory -Force $dist | Out-Null
            '{"policies":{"DisableTelemetry":true,"DisableAppUpdate":true,"DontCheckDefaultBrowser":true,"OverrideFirstRunPage":"","OverridePostUpdatePage":"","NoDefaultBookmarks":true,"DisableFirefoxStudies":true,"SkipTermsOfUse":true,"UserMessaging":{"WhatsNew":false,"ExtensionRecommendations":false,"FeatureRecommendations":false,"SkipOnboarding":true}}}' |
                Set-Content "$dist\policies.json" -Encoding ascii
            # D213: Firefox on Windows 11 asks to be pinned at its first start (Mozilla bug 1855340), and that box took the
            # test's keys on GitHub's runner. Windows' own "no pinning" policy, on this throwaway machine only.
            foreach ($hive in 'HKLM:', 'HKCU:') {
                $key = "$hive\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer"
                New-Item -Force $key -ErrorAction SilentlyContinue | Out-Null
                New-ItemProperty -Path $key -Name NoPinningToTaskbar -Value 1 -PropertyType DWord -Force -ErrorAction SilentlyContinue | Out-Null
            }
        }
        'vscode' { Run $i.FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /MERGETASKS=!runcode,!desktopicon' }
        'notepadpp' { Run $i.FullName '/S' }
        'obsidian' { Run $i.FullName '/S' }
        'obs' { Run $i.FullName '/S' }
        'libreoffice' { Run 'msiexec.exe' "/i `"$($i.FullName)`" /qn /norestart REGISTER_ALL_MSO_TYPES=0 ISCHECKFORPRODUCTUPDATES=0 QUICKSTART=0" }
    }
}
"done" | Add-Content $log

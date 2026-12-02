# D198: runs inside Windows Sandbox (Windows PowerShell 5.1) before the app tests. Installs the apps the tests type into
# from the installers fetch-test-apps.ps1 cached (copied to C:\ga\apps; the sandbox has no network), silently, and sets
# each up so it opens straight onto a blank document: no first-run pages, no update checks, no telemetry.
param([string]$Apps = '')
$ErrorActionPreference = 'Continue'
$log = 'C:\ga\out\apps.log'
$want = $Apps -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }
function Installer($name) { Get-ChildItem "C:\ga\apps\$name" -File -ErrorAction SilentlyContinue | Where-Object Extension -in '.exe', '.msi' | Select-Object -First 1 }
function Run($file, $arguments) { $p = Start-Process $file -ArgumentList $arguments -Wait -PassThru;   # not $args: PowerShell's own
    "  exit $($p.ExitCode)" | Add-Content $log }

foreach ($name in $want) {
    $i = Installer $name
    if (-not $i) { "$name`: no installer" | Add-Content $log; continue }
    "$name`: installing $($i.Name)" | Add-Content $log
    switch ($name) {
        'firefox' {
            Run 'msiexec.exe' "/i `"$($i.FullName)`" /qn /norestart"
            # Enterprise policies: no first-run or "make default" pages, no updates, no telemetry.
            $dist = 'C:\Program Files\Mozilla Firefox\distribution'
            New-Item -ItemType Directory -Force $dist | Out-Null
            '{"policies":{"DisableTelemetry":true,"DisableAppUpdate":true,"DontCheckDefaultBrowser":true,"OverrideFirstRunPage":"","OverridePostUpdatePage":"","NoDefaultBookmarks":true,"DisableFirefoxStudies":true,"SkipTermsOfUse":true,"UserMessaging":{"WhatsNew":false,"ExtensionRecommendations":false,"FeatureRecommendations":false,"SkipOnboarding":true}}}' |
                Set-Content "$dist\policies.json" -Encoding ascii
        }
        'vscode' { Run $i.FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /MERGETASKS=!runcode,!desktopicon' }
        'notepadpp' { Run $i.FullName '/S' }
        'obsidian' { Run $i.FullName '/S' }
        'obs' { Run $i.FullName '/S' }
        'libreoffice' { Run 'msiexec.exe' "/i `"$($i.FullName)`" /qn /norestart REGISTER_ALL_MSO_TYPES=0 ISCHECKFORPRODUCTUPDATES=0 QUICKSTART=0" }
    }
}
"done" | Add-Content $log

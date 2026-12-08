#requires -Version 7
<#
.SYNOPSIS
  D81: publishes what this PC's Global Autocorrect learned per program (counts only, never text) into the GitHub source.

.DESCRIPTION
  Reads %APPDATA%\GlobalAutocorrect\apphealth.json (per program: fixes written, failed checks, stuck fields, undos),
  writes it as this PC's file in data/learning (replaced, never added to), rebuilds the brain's profiles and mistakes
  (brain/brain.json, D102) from every PC's file, and commits and pushes only those files. Programs with fewer than 5
  events are left out. Nothing is sent if nothing changed or if the brain written wouldn't load. D138: it goes to the
  brain-candidate branch, and the Brain gate workflow merges it into main only if the stress runs and the real-model
  test pass with it.

  D102: the brain is data, so no build, tests or release follow: every running copy downloads it within 15 minutes.
  D241: also publishes the app's last day of performance and lag lines (numbers and program names only) as
  data/learning/perf/<id>.txt, and always runs GitHub main's version of this script and of DataGen.

  -Register adds a daily Windows scheduled task that runs this script (default 18:00) with no window at all (conhost
  --headless: Windows Terminal ignores -WindowStyle Hidden and opened a window); -Unregister removes it.
#>
param(
    [switch]$Register,
    [switch]$Unregister,
    [string]$At = '18:00',
    [switch]$NoPush
)
$ErrorActionPreference = 'Stop'
$repo = if ($env:GA_PUBLISH_REPO) { $env:GA_PUBLISH_REPO } else { Split-Path $PSScriptRoot -Parent }

# D241: the daily task runs this file from the user's checkout, which may be old. Run GitHub main's version of this
# script instead, once, so a change here needs no `git pull` on the PC.
if (-not $Register -and -not $Unregister -and -not $env:GA_PUBLISH_LATEST) {
    $latest = $null
    Push-Location $repo
    try {
        git fetch -q origin main 2>$null
        if ($LASTEXITCODE -eq 0) { $latest = git show origin/main:scripts/publish-learning.ps1 2>$null; if ($LASTEXITCODE -ne 0) { $latest = $null } }
    }
    finally { Pop-Location }
    if ($latest) {
        $tmp = Join-Path ([IO.Path]::GetTempPath()) "ga-publish-learning-$PID.ps1"
        ($latest -join "`n") | Set-Content $tmp -Encoding utf8
        $env:GA_PUBLISH_LATEST = '1'
        $env:GA_PUBLISH_REPO = $repo
        try { & $tmp @PSBoundParameters; $code = $LASTEXITCODE }
        finally { Remove-Item $tmp -ErrorAction SilentlyContinue; Remove-Item Env:GA_PUBLISH_LATEST, Env:GA_PUBLISH_REPO -ErrorAction SilentlyContinue }
        exit $code
    }
}
$task = 'Global Autocorrect - publish learning'

if ($Unregister) {
    Unregister-ScheduledTask -TaskName $task -Confirm:$false -ErrorAction SilentlyContinue
    "Removed the daily task '$task'."
    return
}
if ($Register) {
    # D102: conhost --headless gives the script (and the dotnet and git it runs) a console nobody sees.
    $conhost = Join-Path $env:SystemRoot 'System32\conhost.exe'
    $action = New-ScheduledTaskAction -Execute $conhost -Argument "--headless `"$((Get-Command pwsh).Source)`" -NoProfile -NonInteractive -File `"$PSCommandPath`"" -WorkingDirectory $repo
    $trigger = New-ScheduledTaskTrigger -Daily -At $At
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -DontStopOnIdleEnd -ExecutionTimeLimit (New-TimeSpan -Minutes 20)
    Register-ScheduledTask -TaskName $task -Action $action -Trigger $trigger -Settings $settings -Description 'D81: publish what Global Autocorrect learned per program (counts only) to the GitHub source.' -Force | Out-Null
    "Registered the daily task '$task' at $At."
    return
}

$data = Join-Path $env:APPDATA 'GlobalAutocorrect'
$local = Join-Path $data 'apphealth.json'
if (-not (Test-Path $local) -and -not (Test-Path (Join-Path $data 'mistakes.json'))) { "learning: nothing learned yet on this PC"; return }

# A random id for this PC's file, so each PC replaces only its own counts. It says nothing about the PC or the user.
$idFile = Join-Path $data 'install-id'
if (-not (Test-Path $idFile)) { [guid]::NewGuid().ToString('N').Substring(0, 12) | Set-Content $idFile -NoNewline }
$pc = (Get-Content $idFile -Raw).Trim()

$log = Join-Path $data 'publish-learning.log'
function Log($m) { "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $m" | Add-Content $log; $m }

Push-Location $repo
try {
    # D138: a lesson never goes straight to every PC. It is built on top of GitHub's main, sent to the brain-candidate
    # branch, and the Brain gate workflow (stress runs and the real-model test, with that brain built in) merges it into
    # main only if they pass. Built from main's own files with a separate index, so this checkout and its branch are left
    # exactly as they were (it publishes from any branch, and never commits here).
    $paths = @('data/learning', 'brain/brain.json')   # D81, D84, D102
    git fetch -q origin main 2>$null
    if ($LASTEXITCODE -ne 0) { Log "learning: couldn't reach GitHub: nothing published"; exit 1 }
    git checkout -q origin/main -- $paths    # every PC's latest counts, then this PC's on top
    # D241: DataGen as GitHub main has it (this checkout may be old), built in a worktree of its own.
    $wt = Join-Path ([IO.Path]::GetTempPath()) "ga-datagen-$PID"
    git worktree add -q --detach $wt origin/main 2>$null
    $project = if ($LASTEXITCODE -eq 0) { Join-Path $wt 'tools/GlobalAutocorrect.DataGen' } else { 'tools/GlobalAutocorrect.DataGen' }
    try { $out = dotnet run --project $project -c Release -- learning --local $local --pc $pc --dir data/learning --out brain/brain.json 2>&1; $built = $LASTEXITCODE }
    finally { if (Test-Path $wt) { git worktree remove --force $wt 2>$null } }
    if ($built -ne 0) { git checkout -q HEAD -- $paths; Log "learning: DataGen failed: nothing published"; exit 1 }
    Log ($out | Select-Object -Last 1)

    # D241 (user: "include cpu, memory usage etc to track the program and see why there is lag"): the app's own
    # performance and lag lines from the last day (numbers and program names only: D94's "perf:" and D225's "lag:"
    # lines, nothing else from the log), so a slow day can be read without asking the user for anything.
    $diag = Join-Path $data 'diagnostics.log'
    if (Test-Path $diag) {
        $since = (Get-Date).AddDays(-1)
        $lines = Get-Content $diag | Where-Object {
            $_ -match '^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d) (perf|lag): [A-Za-z0-9_.=%, ()\-]*$' -and
            [datetime]::ParseExact($Matches[1], 'yyyy-MM-dd HH:mm:ss', $null) -ge $since
        } | Select-Object -Last 1500
        if ($lines) {
            New-Item -ItemType Directory -Force -Path 'data/learning/perf' | Out-Null
            $lines | Set-Content "data/learning/perf/$pc.txt" -Encoding utf8
            Log "learning: $(@($lines).Count) performance lines (D241)"
        }
    }

    $index = Join-Path ([IO.Path]::GetTempPath()) "ga-brain-index-$PID"
    $env:GIT_INDEX_FILE = $index
    try {
        git read-tree origin/main
        git add -- $paths
        $tree = (git write-tree).Trim()
        $base = (git rev-parse origin/main).Trim()
        $same = $tree -eq (git rev-parse "origin/main^{tree}").Trim()
        $commit = if ($same) { $null } else { (git commit-tree $tree -p $base -m "Brain: learned from real use (D81, D84, D102, counts only)").Trim() }
    }
    finally { Remove-Item Env:GIT_INDEX_FILE; Remove-Item $index -ErrorAction SilentlyContinue }
    git checkout -q HEAD -- $paths           # the checkout back as it was
    if (-not $commit) { Log "learning: nothing new to publish"; return }
    if (-not $NoPush) {
        git push -q --force origin "${commit}:refs/heads/brain-candidate"
        if ($LASTEXITCODE -ne 0) { Log "learning: the push to brain-candidate failed: tried again tomorrow"; exit 1 }
    }
    Log "learning: candidate $($commit.Substring(0, 7)) $(if ($NoPush) { 'made (not sent: -NoPush)' } else { 'sent to the brain gate (D138)' })"
}
finally { Pop-Location }

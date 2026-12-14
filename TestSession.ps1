$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Session.ps1')
$path = Join-Path $PSScriptRoot ('hosts-test-' + [guid]::NewGuid().ToString('N'))
$enc = [Text.Encoding]::GetEncoding(28591)
$base = $enc.GetString([byte[]](239,187,191)) + "# nota: " + [char]233 + "`r`n127.0.0.1 local.example"
$id = [guid]::NewGuid().ToString('N')
$ticks = [datetime]::UtcNow.AddHours(1).Ticks
function Assert($test, $label) { if (!$test) { throw $label }; Write-Output "OK $label" }
function Contents { return $enc.GetString([IO.File]::ReadAllBytes($path)) }
try {
    [IO.File]::WriteAllBytes($path, $enc.GetBytes($base))
    $script:registered = $false
    $code = Change-Session $path start $id $ticks @('site.test') @('site.test','www.site.test') { $script:registered = $true }
    Assert ($code -eq 0 -and $registered) 'Start registers cleanup before blocking'
    $blocked = Contents
    Assert ($blocked.Contains(":: www.site.test # RitmoFoco-v1 $id") -and $blocked.Contains("0.0.0.0 site.test # RitmoFoco-v1 $id")) 'IPv4 and IPv6'
    Assert ((Change-Session $path start $id $ticks @('site.test') @('site.test') {}) -eq 12) 'Cannot replace active session'
    $code = Change-Session $path add $id 0 @('other.test') @('other.test','www.other.test') { throw 'Add must never reschedule' }
    Assert ($code -eq 0) 'Add within existing session'
    $extended = Contents
    Assert ($extended.Contains("# RitmoFoco-v1 $id $ticks site.test,other.test") -and $extended.Contains(":: site.test #") -and $extended.Contains("0.0.0.0 www.other.test #")) 'Preserves original block and deadline, adds new mappings'
    $code = Change-Session $path add $id 0 @('other.test') @('other.test','www.other.test') {}
    Assert ($code -eq 0 -and (Contents) -ceq $extended) 'Duplicate addition is idempotent'
    Assert ((Change-Session $path add ('b'*32) 0 @('later.test') @('later.test') {}) -eq 14 -and (Contents) -ceq $extended) 'Stale window cannot edit another session'
    Assert ((Change-Session $path add $id 0 @('local.example') @('local.example') {}) -eq 13 -and (Contents) -ceq $extended) 'Conflict leaves complete prior list intact'
    $tooMany = @(1..50 | ForEach-Object { "d$_.test" })
    Assert ((Change-Session $path add $id 0 $tooMany $tooMany {}) -eq 16 -and (Contents) -ceq $extended) 'Combined domain limit enforced'
    $blocked = $extended
    $newTicks = ([DateTime]::new($ticks,[DateTimeKind]::Utc)).AddMinutes(15).Ticks
    $code = Change-Session $path extend $id 15 @() @() {
        param($old,$new)
        if ($new - $old -ne [TimeSpan]::FromMinutes(15).Ticks) { throw 'Wrong deadlines' }
    }
    Assert ($code -eq 0 -and (Contents) -ceq $blocked.Replace([string]$ticks,[string]$newTicks)) 'Extension changes only the deadline'
    try { $null = Change-Session $path extend $id 5 @() @() { throw 'scheduler failed' } } catch { }
    Assert ((Contents) -ceq $blocked.Replace([string]$ticks,[string]$newTicks)) 'Failed scheduling preserves the deadline'
    Assert ((Change-Session $path extend $id 20 @() @() {}) -eq 10) 'Unsupported extension rejected'
    $ticks = $newTicks
    $blocked = Contents
    Assert ((Change-Session $path expire $id 0 @() @() {}) -eq 14 -and (Contents) -ceq $blocked) 'Early expiry rejected'
    $null = Change-Session $path stop ('a'*32) 0 @() @() {}
    Assert ((Contents) -ceq $blocked) 'Stale cleanup cannot remove a different session'
    $added = "`n# outra ferramenta`n"
    [IO.File]::AppendAllText($path,$added,$enc)
    $null = Change-Session $path stop $id 0 @() @() {}
    Assert ((Contents) -ceq ($base + $added)) 'Manual release preserves BOM, original bytes and later edits'
    $null = Change-Session $path stop $id 0 @() @() {}
    Assert ((Contents) -ceq ($base + $added)) 'Repeated cleanup is harmless'
    Assert ((Change-Session $path start $id $ticks @('local.example') @('local.example') {}) -eq 13) 'Existing conflicting mapping preserved'
    try { $null = Change-Session $path start $id $ticks @('site.test') @('site.test') { throw 'scheduler' } } catch { }
    Assert ((Contents) -ceq ($base + $added)) 'Scheduler failure leaves original file intact'
    [IO.File]::WriteAllBytes($path,$enc.GetBytes($blocked.Replace([string]$ticks, [string][datetime]::UtcNow.AddMinutes(-1).Ticks)))
    Assert ((Change-Session $path add $id 0 @('late.test') @('late.test') {}) -eq 14) 'Expired session rejects additions'
    Assert ((Change-Session $path extend $id 5 @() @() {}) -eq 14) 'Expired session cannot be extended'
    $code = Change-Session $path expire $id 0 @() @() {}
    Assert ($code -eq 0 -and (Contents) -ceq $base) 'Deadline releases session'
    $testSites = @('site.test')
    $testNames = @('site.test','www.site.test')
    $probe = Test-FocusBlock $path $id $testSites $testNames {}
    Assert ($probe -eq 0 -and (Contents) -ceq $base) 'Instant test verifies mappings and releases them before returning'
    $null = Change-Session $path start $id $ticks $testSites $testNames {}
    $beforeProbe = Contents
    $otherId = [guid]::NewGuid().ToString('N')
    Assert ((Test-FocusBlock $path $otherId $testSites $testNames {}) -eq 12 -and (Contents) -ceq $beforeProbe) 'Instant test leaves a running session intact'
    $null = Change-Session $path stop $id 0 @() @() {}
    $unlimited = [datetime]::MaxValue.Ticks
    $code = Change-Session $path start $id $unlimited $testSites $testNames { throw 'Unexpected deadline' }
    Assert ($code -eq 0) 'Open-ended session starts without a scheduled expiry'
    Assert ((Change-Session $path expire $id 0 @() @() {}) -eq 14) 'Recovery leaves an open-ended session active'
    Assert ((Change-Session $path stop $id 0 @() @() {}) -eq 0 -and (Contents) -ceq $base) 'Explicit stop restores hosts for open-ended session'
    $orphan = "0.0.0.0 site.test # RitmoFoco-v1 $id" + [Environment]::NewLine
    [IO.File]::WriteAllBytes($path,$enc.GetBytes($orphan + $base))
    Assert ((Change-Session $path expire $otherId 0 @() @() {}) -eq 0 -and (Contents) -ceq ($orphan + $base)) 'Orphan cleanup respects session identity'
    Assert ((Change-Session $path expire $id 0 @() @() {}) -eq 0 -and (Contents) -ceq $base) 'Recovery removes orphan mappings after a missing header'
    $trialStarted = [DateTime]::UtcNow
    $code = Change-Session $path trial $id 0 @('example.org') @('example.org','www.example.org') {
        param($deadline)
        $script:trialDeadline = $deadline
    }
    $trial = Contents
    Clear-FocusBlocks $path
    Assert ((Contents) -ceq $base) 'Uninstall during focus preserves exact original bytes'
    Clear-FocusBlocks $path
    Assert ((Contents) -ceq $base) 'Uninstall cleanup is idempotent'
    [IO.File]::WriteAllBytes($path,$enc.GetBytes($trial))
    Assert ($code -eq 0 -and $trialDeadline -ge $trialStarted.AddMinutes(1).Ticks -and $trialDeadline -le [DateTime]::UtcNow.AddMinutes(1).Ticks) 'Guided test schedules one minute'
    Assert ($trial.Contains("# RitmoFoco-v1 $id $trialDeadline example.org") -and $trial.Contains("0.0.0.0 www.example.org # RitmoFoco-v1 $id")) 'Guided test applies the scheduled deadline and both addresses'
    Assert ((Change-Session $path expire $id 0 @() @() {}) -eq 14 -and (Contents) -ceq $trial) 'Guided test stays blocked before the deadline'
    [IO.File]::WriteAllBytes($path,$enc.GetBytes($trial.Replace([string]$trialDeadline, [string][DateTime]::UtcNow.AddSeconds(-1).Ticks)))
    Assert ((Change-Session $path expire $id 0 @() @() {}) -eq 0 -and (Contents) -ceq $base) 'Guided test removes its actual mappings on expiry'
} finally {
    if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }
    if ([IO.File]::Exists($path + '.ritmofoco.lock')) { [IO.File]::Delete($path + '.ritmofoco.lock') }
}

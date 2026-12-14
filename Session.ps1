param(
    [ValidateSet('start','probe','add','extend','expire','stop')][string]$operation,
    [ValidatePattern('^[a-f0-9]{32}$')][string]$sessionId,
    [long]$until, [string]$siteCsv, [string]$hostCsv
)
$ErrorActionPreference = 'Stop'
function Open-Lock($path) {
    for ($attempt = 0; $attempt -lt 40; $attempt++) {
        try { return [IO.File]::Open($path, 'OpenOrCreate', 'ReadWrite', 'None') }
        catch [IO.IOException] { if ($attempt -eq 39) { throw }; Start-Sleep -Milliseconds 100 }
    }
}
function Write-Hosts($path, $content, $encoding) {
    $tmp = Join-Path ([IO.Path]::GetDirectoryName($path)) ([Guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [IO.File]::WriteAllBytes($tmp, $encoding.GetBytes($content))
        if ([IO.File]::Exists($path)) { [IO.File]::Replace($tmp, $path, [NullString]::Value) }
        else { [IO.File]::Move($tmp, $path) }
    } finally { if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) } }
}
function Change-Session($path, $mode, $id, $ticks, $sites, $names, $register) {
    $guard = Open-Lock ($path + '.ritmofoco.lock')
    try {
        # Latin-1 is a byte-preserving transport for existing ANSI and UTF-8 content.
        $enc = [Text.Encoding]::GetEncoding(28591)
        $raw = if ([IO.File]::Exists($path)) { $enc.GetString([IO.File]::ReadAllBytes($path)) } else { '' }
        $original = $raw
        if ($raw.Contains([char]0)) { throw 'Unsupported hosts encoding' }
        $bom = $enc.GetString([byte[]](239,187,191))
        $prefix = ''
        if ($raw.StartsWith($bom, [StringComparison]::Ordinal)) { $prefix = $bom; $raw = $raw.Substring(3) }
        $marker = '(?m)^# RitmoFoco-v1 ([a-f0-9]{32}) ([0-9]+) ([a-z0-9.,-]+)\r?$'
        $current = [regex]::Match($raw, $marker)
        if ($mode -in @('start','trial','add')) {
            if ($mode -eq 'add') {
                if (!$current.Success -or $current.Groups[1].Value -ne $id) { return 14 }
                $ticks = [long]$current.Groups[2].Value
                $sites = @(@($current.Groups[3].Value -split ',') + @($sites) | Select-Object -Unique)
                if ($sites.Count -gt 50 -or ($sites -join ',').Length -gt 2000) { return 16 }
            } elseif ($current.Success) { return 12 }
            if ($mode -eq 'trial') { $ticks = [DateTime]::UtcNow.AddMinutes(1).Ticks }
            if ([DateTime]::UtcNow.Ticks -ge $ticks) { return 14 }
            $included = @{}
            # A pre-existing mapping could take priority over the block.
            foreach ($line in ($raw -split '\n')) {
                if ($mode -eq 'add' -and $line -match ("^(0\.0\.0\.0|::) ([a-z0-9.-]+) # RitmoFoco-v1 " + $id + "\r?$")) {
                    $included[$Matches[1] + ' ' + $Matches[2]] = $true
                    continue
                }
                $parts = (($line -split '#',2)[0].Trim() -split '\s+')
                if ($parts.Count -gt 1) {
                    foreach ($alias in $parts[1..($parts.Count-1)]) { if ($names -contains $alias.TrimEnd('.')) { return 13 } }
                }
            }
            $lines = @("# RitmoFoco-v1 $id $ticks $($sites -join ',')")
            foreach ($name in $names) {
                foreach ($address in @('0.0.0.0','::')) {
                    if (!$included.ContainsKey("$address $name")) { $lines += "$address $name # RitmoFoco-v1 $id" }
                }
            }
            if ($mode -eq 'add') {
                $next = $raw.Substring(0,$current.Index) + ($lines -join "`r`n") + "`r" + $raw.Substring($current.Index + $current.Length)
                if ($next -ceq $raw) { return 0 }
            } else { $next = ($lines -join "`r`n") + "`r`n" + $raw }
        } elseif ($mode -eq 'extend') {
            if (!$current.Success -or $current.Groups[1].Value -ne $id) { return 14 }
            $previous = [long]$current.Groups[2].Value
            $now = [DateTime]::UtcNow
            if ($previous -le $now.Ticks) { return 14 }
            if ($ticks -notin @(5,10,15)) { return 10 }
            if ($previous -eq [datetime]::MaxValue.Ticks) { return 17 }
            $newEnd = ([DateTime]::new($previous,[DateTimeKind]::Utc)).AddMinutes($ticks)
            if ($newEnd -gt $now.AddDays(1)) { return 17 }
            $deadline = $current.Groups[2]
            $next = $raw.Remove($deadline.Index,$deadline.Length).Insert($deadline.Index,[string]$newEnd.Ticks)
            & $register $previous $newEnd.Ticks
        } elseif ($mode -in @('stop','expire')) {
            # A lost header must not leave the scheduled session's exact mappings behind.
            if ($id -cnotmatch '^[a-f0-9]{32}$') { return 10 }
            if ($mode -eq 'expire' -and $current.Success -and $current.Groups[1].Value -eq $id -and [DateTime]::UtcNow.Ticks -lt [long]$current.Groups[2].Value) { return 14 }
            $owned = '(?m)^(?:# RitmoFoco-v1 ' + $id + ' [0-9]+ [a-z0-9.,-]+|(?:0\.0\.0\.0|::) [a-z0-9.-]+ # RitmoFoco-v1 ' + $id + ')\r?(?:\n|$)'
            $next = [regex]::Replace($raw, $owned, '')
            if ([string]::Equals($next,$raw,[StringComparison]::Ordinal)) { return 0 }
        } else { return 10 }
        if ($mode -in @('start','trial') -and $ticks -ne [datetime]::MaxValue.Ticks) { & $register $ticks }
        $live = if ([IO.File]::Exists($path)) { $enc.GetString([IO.File]::ReadAllBytes($path)) } else { '' }
        if (![string]::Equals($live, $original, [StringComparison]::Ordinal)) { throw 'Hosts changed during update' }
        Write-Hosts $path ($prefix + $next) $enc
        if ($path -eq (Join-Path ([Environment]::SystemDirectory) 'drivers\etc\hosts')) {
            # The system resolver cache may otherwise retain an old positive or negative answer.
            try { & (Join-Path ([Environment]::SystemDirectory) 'ipconfig.exe') /flushdns | Out-Null } catch { }
        }
        return 0
    } finally { $guard.Dispose() }
}
# Uninstall can run after a crash. Only remove mappings created by this app,
# including orphaned mappings whose deadline header is already gone.
function Clear-FocusBlocks($path) {
    $guard = Open-Lock ($path + '.ritmofoco.lock')
    try {
        if (![IO.File]::Exists($path)) { return }
        $enc = [Text.Encoding]::GetEncoding(28591)
        $bytes = [IO.File]::ReadAllBytes($path)
        $raw = $enc.GetString($bytes)
        if ($raw.Contains([char]0)) { throw 'Unsupported hosts encoding' }
        $bom = $enc.GetString([byte[]](239,187,191))
        $offset = if ($raw.StartsWith($bom,[StringComparison]::Ordinal)) { 3 } else { 0 }
        $owned = '(?m)^(?:# RitmoFoco-v1 [a-f0-9]{32} [0-9]+ [a-z0-9.,-]+|(?:0\.0\.0\.0|::) [a-z0-9.-]+ # RitmoFoco-v1 [a-f0-9]{32})\r?(?:\n|$)'
        $clean = $raw.Substring(0,$offset) + [regex]::Replace($raw.Substring($offset),$owned,'')
        if ($clean -match '(?m)^(?:# |(?:0\.0\.0\.0|::) \S+ # )RitmoFoco-v1 ') { throw 'Unexpected Ritmo Foco entry' }
        if ([string]::Equals($raw,$clean,[StringComparison]::Ordinal)) { return }
        if (![string]::Equals($raw,$enc.GetString([IO.File]::ReadAllBytes($path)),[StringComparison]::Ordinal)) { throw 'Hosts changed during uninstall' }
        Write-Hosts $path $clean $enc
        if (![string]::Equals($clean,$enc.GetString([IO.File]::ReadAllBytes($path)),[StringComparison]::Ordinal)) { throw 'Hosts verification failed' }
        if ($path -eq (Join-Path ([Environment]::SystemDirectory) 'drivers\etc\hosts')) {
            & (Join-Path ([Environment]::SystemDirectory) 'ipconfig.exe') /flushdns | Out-Null
            if ($LASTEXITCODE) { throw 'Falha ao limpar cache DNS.' }
        }
    } finally { $guard.Dispose() }
}
function Task-Service {
    $scheduler = New-Object -ComObject 'Schedule.Service'
    $scheduler.Connect()
    return $scheduler
}
function End-Definition($service) {
    $definition = $service.NewTask(0)
    $settings = $definition.Settings
    $settings.DisallowStartIfOnBatteries = $false
    $settings.StopIfGoingOnBatteries = $false
    $settings.StartWhenAvailable = $true
    $settings.RestartCount = 5
    $settings.RestartInterval = 'PT1M'
    $trigger = $definition.Triggers.Create(1)
    # Round up to the next second to avoid firing before the precise deadline.
    $trigger.StartBoundary = ([DateTime]::new($until, [DateTimeKind]::Utc)).AddSeconds(1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
    $null = $definition.Triggers.Create(8) # Also reconcile an overdue session after a reboot.
    $action = $definition.Actions.Create(0)
    $action.Path = Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
    $action.Arguments = '-NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File "' + $PSCommandPath + '" -operation expire -sessionId ' + $sessionId
    return $definition
}
function Register-End($deadline) {
    $until = $deadline
    $service = Task-Service
    $definition = End-Definition $service
    $folder = $service.GetFolder('\')
    $null = $folder.RegisterTaskDefinition($task, $definition, 2, 'S-1-5-18', $null, 5)
}
function Extend-End($previous, $newTicks) {
    $folder = (Task-Service).GetFolder('\')
    $definition = $folder.GetTask($task).Definition
    # Retain the current deadline in case publishing the new hosts file fails.
    $oldBoundary = ([DateTime]::new($previous,[DateTimeKind]::Utc)).AddSeconds(1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
    for ($i = $definition.Triggers.Count; $i -ge 1; $i--) {
        $existing = $definition.Triggers.Item($i)
        if ($existing.Type -eq 1) { $definition.Triggers.Remove($i) }
    }
    $fallback = $definition.Triggers.Create(1)
    $fallback.StartBoundary = $oldBoundary
    $trigger = $definition.Triggers.Create(1)
    $trigger.StartBoundary = ([DateTime]::new($newTicks,[DateTimeKind]::Utc)).AddSeconds(1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
    $null = $folder.RegisterTaskDefinition($task, $definition, 4, 'S-1-5-18', $null, 5)
}
function Test-FocusBlock($path, $id, $sites, $names, $register) {
    $enc = [Text.Encoding]::GetEncoding(28591)
    $tag = '# RitmoFoco-v1 ' + $id
    $code = 10
    $verified = $false
    try {
        # The scheduled deadline is a fallback if the test is interrupted.
        $code = Change-Session $path trial $id 0 $sites $names $register
        if ($code -eq 0) {
            $lines = [IO.File]::ReadAllLines($path,$enc)
            $verified = $true
            foreach ($name in $names) {
                if ($lines -cnotcontains "0.0.0.0 $name $tag" -or $lines -cnotcontains ":: $name $tag") {
                    $verified = $false
                    break
                }
            }
        }
    } catch { $code = 10 }
    finally {
        if ($code -eq 0 -or $code -eq 10) {
            try {
                # Stop accepts only the ID of this test, including after a partial failure.
                $null = Change-Session $path stop $id 0 @() @() {}
                if ([IO.File]::Exists($path) -and [IO.File]::ReadAllText($path,$enc).Contains($tag)) { $code = 18 }
            } catch { $code = 18 }
        }
    }
    if ($code -eq 0 -and !$verified) { return 19 }
    return $code
}

function Invoke-Session {
    $path = Join-Path ([Environment]::SystemDirectory) 'drivers\etc\hosts'
    $task = 'RitmoFoco-' + $sessionId
    try {
        $domains = $siteCsv -split ','
        $hostsList = $hostCsv -split ','
        $register = if ($operation -eq 'extend') { ${function:Extend-End} } else { ${function:Register-End} }
        if ($operation -eq 'probe') {
            $code = Test-FocusBlock $path $sessionId $domains $hostsList $register
            if ($code -ne 18) {
                try { (Task-Service).GetFolder('\').DeleteTask($task, 0) } catch { }
                [IO.File]::Delete($PSCommandPath)
            }
            return $code
        }
        $code = Change-Session $path $operation $sessionId $until $domains $hostsList $register
        if ($code -eq 14 -and $operation -eq 'expire') { return 0 }
        if ($code -eq 0 -and $operation -in @('stop','expire')) {
            try { (Task-Service).GetFolder('\').DeleteTask($task, 0) } catch { }
            [IO.File]::Delete($PSCommandPath)
        }
        return $code
    } catch {
        if ($operation -in @('start','trial')) {
            try { (Task-Service).GetFolder('\').DeleteTask($task, 0) } catch { }
        }
        return 10
    }
}
if ($MyInvocation.InvocationName -ne '.') { exit (Invoke-Session) }

#Requires -Version 5.1
#Requires -RunAsAdministrator
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(Mandatory,ParameterSetName = 'Install')]
    [ValidatePattern('\A[a-fA-F0-9]{64}\z')][string]$Sha256,
    [Parameter(ParameterSetName = 'Install')][switch]$RegistrarNoWindows,
    [Parameter(Mandatory,ParameterSetName = 'Remove')][switch]$Desinstalar,
    [switch]$Assistente
)
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitProcess) { throw 'Use Windows PowerShell de 64 bits.' }
$system = [Security.Principal.SecurityIdentifier]::new('S-1-5-18')
$admins = [Security.Principal.SecurityIdentifier]::new('S-1-5-32-544')
$users = [Security.Principal.SecurityIdentifier]::new('S-1-5-32-545')
$target = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Ritmo Foco'
$app = Join-Path $target 'RitmoFoco.exe'
$uninstaller = Join-Path $target 'Desinstalar.exe'
$registry = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RitmoFoco'
$taskName = 'RitmoFoco-Recuperacao'
$shortcut = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Ritmo Foco.lnk'

function Assert-Protected($path) {
    if (([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Destino redirecionado: $path" }
    $acl = Get-Acl -LiteralPath $path
    $owner = $acl.GetOwner([Security.Principal.SecurityIdentifier])
    if ($owner -ne $system -and $owner -ne $admins) { throw "Proprietario inesperado em $path" }
    $writes = [Security.AccessControl.FileSystemRights]('Write,Delete,DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership')
    foreach ($ace in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])) {
        if ($ace.AccessControlType -ne 'Allow' -or ($ace.PropagationFlags -band [Security.AccessControl.PropagationFlags]::InheritOnly)) { continue }
        if (($ace.FileSystemRights -band $writes) -and $ace.IdentityReference -ne $system -and $ace.IdentityReference -ne $admins) {
            throw "Permissao de escrita inesperada em $path"
        }
    }
}

$hostsFile = Join-Path ([Environment]::SystemDirectory) 'drivers\etc\hosts'
# Only a process from the installation being updated can hold these binaries open.
if (Get-Process -Name RitmoFoco -ErrorAction SilentlyContinue | Where-Object { $_.Path -ieq $app }) {
    if ($Assistente) { exit 21 }
    throw 'Feche o Ritmo Foco antes de continuar.'
}

if ($Desinstalar) {
    if (Test-Path -LiteralPath $target) { Assert-Protected $target }
    if (Test-Path -LiteralPath $app) { Assert-Protected $app }
    if (Test-Path -LiteralPath $uninstaller) { Assert-Protected $uninstaller }
    . (Join-Path $PSScriptRoot 'Session.ps1')
    Clear-FocusBlocks $hostsFile
    $etc = [IO.Path]::GetDirectoryName($hostsFile)
    $folder = (Task-Service).GetFolder('\')
    foreach ($job in @($folder.GetTasks(1))) {
        if ($job.Name -eq $taskName -or $job.Name -cmatch '^RitmoFoco-[a-f0-9]{32}$') {
            $folder.DeleteTask($job.Name,0)
        }
    }
    foreach ($file in [IO.Directory]::GetFiles($etc,'RitmoFoco-*.ps1')) {
        if ([IO.Path]::GetFileName($file) -cmatch '^RitmoFoco-(?:update-|recovery-)?[a-f0-9]{32}\.ps1$') {
            [IO.File]::Delete($file)
        }
    }
    [IO.File]::Delete($hostsFile + '.ritmofoco.lock')
    [IO.File]::Delete($shortcut)
    [IO.File]::Delete($app)
    [IO.File]::Delete($uninstaller)
    if (Test-Path -LiteralPath $registry) { Remove-Item -LiteralPath $registry }
    if ([IO.Directory]::Exists($target) -and ![IO.Directory]::EnumerateFileSystemEntries($target).GetEnumerator().MoveNext()) {
        [IO.Directory]::Delete($target)
    }
    return
}

$source = Join-Path $PSScriptRoot 'RitmoFoco.exe'
$removerSource = Join-Path $PSScriptRoot 'Desinstalar.exe'
if ($RegistrarNoWindows -and ![IO.File]::Exists($removerSource)) { throw 'Desinstalador ausente no pacote.' }
if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ine $Sha256) { throw 'SHA-256 do executavel divergente.' }
$createdFolder = ![IO.Directory]::Exists($target)
if ($createdFolder) {
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true,$false)
    $acl.SetOwner($admins)
    foreach ($entry in @(@{SID=$system;Rights='FullControl'},@{SID=$admins;Rights='FullControl'},@{SID=$users;Rights='ReadAndExecute'})) {
        $rule = [Security.AccessControl.FileSystemAccessRule]::new($entry.SID,$entry.Rights,'ContainerInherit, ObjectInherit','None','Allow')
        $acl.AddAccessRule($rule)
    }
    $null = [IO.Directory]::CreateDirectory($target,$acl)
}
Assert-Protected $target
foreach ($item in Get-ChildItem -LiteralPath $target -Force) {
    if ($item.PSIsContainer -or $item.Name -notin @('RitmoFoco.exe','Desinstalar.exe')) { throw 'Arquivo inesperado na pasta de instalacao.' }
}
if ([IO.File]::Exists($app)) { Assert-Protected $app }
if ([IO.File]::Exists($uninstaller)) { Assert-Protected $uninstaller }

function Restore-Binaries($backups) {
    $failures = @()
    foreach ($dest in $backups.Keys) {
        try {
            if ($backups[$dest]) { [IO.File]::Replace($backups[$dest],$dest,[NullString]::Value) }
            else { [IO.File]::Delete($dest) }
        } catch { $failures += $_.Exception.Message }
    }
    return $failures
}

function Install-Binary($from,$to,$expectedHash) {
    $temp = Join-Path $target ([Guid]::NewGuid().ToString('N') + '.exe')
    try {
        [IO.File]::Copy($from,$temp,$false)
        if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ine $expectedHash) { throw 'O executavel mudou durante a copia.' }
        $signature = Get-AuthenticodeSignature -LiteralPath $temp
        if ($signature.Status -notin @('Valid','NotSigned')) { throw "Assinatura invalida: $($signature.Status)" }
        $fileAcl = Get-Acl -LiteralPath $temp
        $fileAcl.SetOwner($admins)
        Set-Acl -LiteralPath $temp -AclObject $fileAcl
        Assert-Protected $temp
        if ([IO.File]::Exists($to)) {
            $backup = Join-Path $target ([guid]::NewGuid().ToString('N') + '.bak')
            [IO.File]::Replace($temp,$to,$backup)
            $backups[$to] = $backup
        } else {
            [IO.File]::Move($temp,$to)
            $backups[$to] = $null
        }
    } finally { [IO.File]::Delete($temp) }
}
# Keep backups only in the protected installation folder. A failed rollback
# preserves the backup and reports the error instead of declaring success.
$scheduler = New-Object -ComObject 'Schedule.Service'
$scheduler.Connect()
$root = $scheduler.GetFolder('\')
$oldTask = $null
$healthySchedule = $false
$localSystemName = $system.Translate([Security.Principal.NTAccount]).Value
$systemNames = @('SYSTEM','S-1-5-18','NT AUTHORITY\SYSTEM',$localSystemName,($localSystemName -split '\\')[-1])
foreach ($job in $root.GetTasks(1)) {
    if ($job.Name -eq $taskName) {
        if ($job.Definition.Actions.Count -ne 1 -or $job.Definition.Actions.Item(1).Path -ne $app -or
            $job.Definition.Actions.Item(1).Arguments -ne '--recuperar' -or
            $job.Definition.Principal.UserId -notin $systemNames) {
            throw 'Tarefa de recuperacao inesperada.'
        }
        $oldTask = $job.Xml
        $hasBoot = $false
        $hasInterval = $false
        foreach ($trigger in $job.Definition.Triggers) {
            if (!$trigger.Enabled -or $trigger.EndBoundary) { continue }
            if ($trigger.Type -eq 8) { $hasBoot = $true }
            if ($trigger.Type -eq 1 -and $trigger.Repetition.Interval -eq 'PT5M' -and !$trigger.Repetition.Duration) { $hasInterval = $true }
        }
        $healthySchedule = $job.Enabled -and $hasBoot -and $hasInterval
    }
}
$hadKey = Test-Path -LiteralPath $registry
$oldValues = @{}
if ($hadKey) {
    $keyBefore = Get-Item -LiteralPath $registry
    foreach ($name in $keyBefore.GetValueNames()) {
        $oldValues[$name] = @($keyBefore.GetValue($name,$null,'DoNotExpandEnvironmentNames'),$keyBefore.GetValueKind($name))
    }
}
$oldLink = $null
if ([IO.File]::Exists($shortcut)) {
    if ([IO.File]::GetAttributes($shortcut) -band [IO.FileAttributes]::ReparsePoint) { throw 'Atalho redirecionado.' }
    $oldLink = [IO.File]::ReadAllBytes($shortcut)
}
$backups = @{}
$registryTouched = $shortcutTouched = $taskChanged = $false
try {
    Install-Binary $source $app $Sha256
    if ($RegistrarNoWindows) {
        Install-Binary $removerSource $uninstaller (Get-FileHash -LiteralPath $removerSource -Algorithm SHA256).Hash
    }

    # Existing recovery uses the same installed executable and command line.
    # Leave its schedule intact when replacing the binary.
    if (!$healthySchedule) {
        $definition = $scheduler.NewTask(0)
        $definition.RegistrationInfo.Description = 'Libera bloqueios vencidos do Ritmo Foco se a tarefa principal falhar.'
        $definition.Settings.DisallowStartIfOnBatteries = $false
        $definition.Settings.StopIfGoingOnBatteries = $false
        $definition.Settings.StartWhenAvailable = $true
        $definition.Settings.ExecutionTimeLimit = 'PT2M'
        $null = $definition.Triggers.Create(8)
        $trigger = $definition.Triggers.Create(1)
        $trigger.StartBoundary = [DateTime]::UtcNow.AddMinutes(1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
        $trigger.Repetition.Interval = 'PT5M'
        $action = $definition.Actions.Create(0)
        $action.Path = $app
        $action.Arguments = '--recuperar'
        $null = $root.RegisterTaskDefinition($taskName,$definition,6,'S-1-5-18',$null,5)
        $taskChanged = $true
    }

    $shortcutTouched = $true
    $entry = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
    $entry.TargetPath = $app
    $entry.WorkingDirectory = $target
    $entry.Save()
    if (![IO.File]::Exists($shortcut)) { throw 'Falha ao criar atalho.' }
    if ($RegistrarNoWindows) {
        $registryTouched = $true
        if (!$hadKey) { $null = New-Item -Path $registry }
        $quotedUninstaller = '"' + $uninstaller + '"'
        $values = @{
            DisplayName = 'Ritmo Foco'
            DisplayVersion = [string](Get-Item -LiteralPath $app).VersionInfo.ProductVersion
            InstallLocation = $target
            DisplayIcon = $app
            Publisher = 'Ritmo Foco'
            UninstallString = $quotedUninstaller
            QuietUninstallString = $quotedUninstaller + ' /S'
            NoModify = 1
            NoRepair = 1
        }
        foreach ($key in $values.Keys) {
            $type = if ($values[$key] -is [int]) { 'DWord' } else { 'String' }
            $null = New-ItemProperty -LiteralPath $registry -Name $key -Value $values[$key] -PropertyType $type -Force
        }
    }
} catch {
    $problem = $_.Exception.Message
    $failures = @()
    $failures += @(Restore-Binaries $backups)
    if ($taskChanged) {
        try {
            if ($oldTask) { $null = $root.RegisterTask($taskName,$oldTask,6,'S-1-5-18',$null,5) }
            else { $root.DeleteTask($taskName,0) }
        } catch { $failures += $_.Exception.Message }
    }
    if ($shortcutTouched) {
        try {
            if ($null -ne $oldLink) { [IO.File]::WriteAllBytes($shortcut,$oldLink) }
            else { [IO.File]::Delete($shortcut) }
        } catch { $failures += $_.Exception.Message }
    }
    if ($registryTouched -and (Test-Path -LiteralPath $registry)) {
        try {
            if (!$hadKey) { Remove-Item -LiteralPath $registry }
            else {
                foreach ($name in $values.Keys) {
                    if ($oldValues.ContainsKey($name)) {
                        $null = New-ItemProperty -LiteralPath $registry -Name $name -Value $oldValues[$name][0] -PropertyType $oldValues[$name][1] -Force
                    } elseif ((Get-Item -LiteralPath $registry).GetValueNames() -contains $name) {
                        Remove-ItemProperty -LiteralPath $registry -Name $name
                    }
                }
            }
        } catch { $failures += $_.Exception.Message }
    }
    if ($createdFolder -and ![IO.Directory]::GetFileSystemEntries($target).Length) { [IO.Directory]::Delete($target) }
    if ($failures.Count) { throw "$problem Reversao incompleta: $($failures -join ' / ')" }
    throw $problem
}
foreach ($backup in $backups.Values) { if ($backup) { [IO.File]::Delete($backup) } }
Write-Output 'Ritmo Foco instalado. Abra pelo menu Iniciar.'

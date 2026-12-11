#Requires -Version 5.1
#Requires -RunAsAdministrator
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(Mandatory,ParameterSetName = 'Install')]
    [ValidatePattern('\A[a-fA-F0-9]{64}\z')][string]$Sha256,
    [Parameter(Mandatory,ParameterSetName = 'Remove')][switch]$Desinstalar
)
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitProcess) { throw 'Use Windows PowerShell de 64 bits.' }
$system = [Security.Principal.SecurityIdentifier]::new('S-1-5-18')
$admins = [Security.Principal.SecurityIdentifier]::new('S-1-5-32-544')
$users = [Security.Principal.SecurityIdentifier]::new('S-1-5-32-545')
$target = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Ritmo Foco'
$app = Join-Path $target 'RitmoFoco.exe'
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

if ($Desinstalar) {
    $hostsFile = Join-Path ([Environment]::SystemDirectory) 'drivers\etc\hosts'
    if (Select-String -LiteralPath $hostsFile -Pattern '^# RitmoFoco-v1 ' -Quiet) {
        throw 'Conclua a sessao de foco antes de desinstalar.'
    }
    if (Test-Path -LiteralPath $target) { Assert-Protected $target }
    if (Test-Path -LiteralPath $app) { Assert-Protected $app }
    if (Get-ScheduledTask -TaskPath '\' -TaskName $taskName -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskPath '\' -TaskName $taskName -Confirm:$false
    }
    [IO.File]::Delete($shortcut)
    [IO.File]::Delete($app)
    if ([IO.Directory]::Exists($target) -and ![IO.Directory]::EnumerateFileSystemEntries($target).GetEnumerator().MoveNext()) {
        [IO.Directory]::Delete($target)
    }
    return
}

$source = Join-Path $PSScriptRoot 'RitmoFoco.exe'
if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ine $Sha256) { throw 'SHA-256 do executavel divergente.' }
if (![IO.Directory]::Exists($target)) {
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
    if ($item.Name -ine 'RitmoFoco.exe') { throw 'Arquivo inesperado na pasta de instalacao.' }
}
if ([IO.File]::Exists($app)) { Assert-Protected $app }
$temp = Join-Path $target ([Guid]::NewGuid().ToString('N') + '.exe')
try {
    [IO.File]::Copy($source,$temp,$false)
    if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ine $Sha256) { throw 'O executavel mudou durante a copia.' }
    $signature = Get-AuthenticodeSignature -LiteralPath $temp
    if ($signature.Status -notin @('Valid','NotSigned')) { throw "Assinatura invalida: $($signature.Status)" }
    if ($signature.Status -eq 'NotSigned') { Write-Warning 'Compilacao de teste sem assinatura comercial. SHA-256 conferido.' }
    $fileAcl = Get-Acl -LiteralPath $temp
    $fileAcl.SetOwner($admins)
    Set-Acl -LiteralPath $temp -AclObject $fileAcl
    Assert-Protected $temp
    if ([IO.File]::Exists($app)) { [IO.File]::Replace($temp,$app,[NullString]::Value) }
    else { [IO.File]::Move($temp,$app) }
} finally { [IO.File]::Delete($temp) }

$scheduler = New-Object -ComObject 'Schedule.Service'
$scheduler.Connect()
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
$null = $scheduler.GetFolder('\').RegisterTaskDefinition($taskName,$definition,6,'S-1-5-18',$null,5)

$entry = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
$entry.TargetPath = $app
$entry.WorkingDirectory = $target
$entry.Save()
Write-Output 'Ritmo Foco instalado. Abra pelo menu Iniciar.'

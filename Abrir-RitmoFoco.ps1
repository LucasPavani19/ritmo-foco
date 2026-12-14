$ErrorActionPreference = 'Stop'
# Ask the desktop shell to launch with the interactive user's token.
$shell = New-Object -ComObject Shell.Application
$windowHandle = 0
$desktop = $shell.Windows().FindWindowSW(0,0,8,[ref]$windowHandle,1)
if (!$desktop -or !$windowHandle) { throw 'Windows desktop not available.' }
$folder = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Ritmo Foco'
$desktop.Document.Application.ShellExecute((Join-Path $folder 'RitmoFoco.exe'),'',$folder,'open',1)

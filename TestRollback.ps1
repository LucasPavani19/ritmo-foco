# Load only the file restoration function. Never invoke the elevated installer.
$ErrorActionPreference = 'Stop'
$ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'Instalar.ps1'),[ref]$null,[ref]$null)
$fn = $ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Restore-Binaries'},$false)
. ([scriptblock]::Create($fn.Extent.Text))
$dir = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N')))).FullName
try {
    $app = Join-Path $dir 'app'
    $bak = Join-Path $dir 'backup'
    $new = Join-Path $dir 'new'
    $extra = Join-Path $dir 'extra'
    [IO.File]::WriteAllText($app,'previous')
    [IO.File]::WriteAllText($new,'update')
    [IO.File]::WriteAllText($extra,'new file')
    [IO.File]::Replace($new,$app,$bak)
    $errorsFound = @(Restore-Binaries @{$app=$bak; $extra=$null})
    if ($errorsFound.Count -or [IO.File]::ReadAllText($app) -cne 'previous' -or [IO.File]::Exists($extra)) { throw 'Rollback failed' }
    Write-Output 'OK Restored previous binary and removed new file'
} finally {
    foreach ($file in @($app,$bak,$new,$extra)) { [IO.File]::Delete($file) }
    [IO.Directory]::Delete($dir)
}

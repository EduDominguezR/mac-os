param([Parameter(Mandatory=$true)][ValidateSet('Aplicar','Revertir')][string]$Operacion)
$ErrorActionPreference = 'Stop'
$sub = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons'
$backup = Join-Path $PSScriptRoot 'carpetas-azules-respaldo.xml'
$icon = Join-Path $env:PUBLIC 'MacDock\carpeta-azul.ico'
$machine = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry64')
$key = $null
try {
    if ($Operacion -eq 'Aplicar') {
        if (!(Test-Path -LiteralPath $icon -PathType Leaf)) { throw 'No se encontro el icono de carpeta.' }
        if (!(Test-Path -LiteralPath $backup)) {
            $key = $machine.OpenSubKey($sub)
            $saved = foreach ($name in '3','4') {
                $exists = $null -ne $key -and $key.GetValueNames() -contains $name
                [pscustomobject]@{
                    Name = $name
                    Exists = $exists
                    Kind = $(if ($exists) { [int]($key.GetValueKind($name)) })
                    Value = $(if ($exists) { ,($key.GetValue($name, $null, 'DoNotExpandEnvironmentNames')) })
                }
            }
            if ($key) { $key.Dispose(); $key = $null }
            $tmp = "$backup.$([Guid]::NewGuid().ToString('N')).nuevo"
            try {
                Export-Clixml -InputObject @($saved) -LiteralPath $tmp
                [IO.File]::Move($tmp, $backup)
            } finally {
                if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp }
            }
        }
    } elseif (!(Test-Path -LiteralPath $backup -PathType Leaf)) {
        throw 'No hay respaldo de los valores originales de Carpetas azules. No se cambiara el registro.'
    }
    $saved = Import-Clixml -LiteralPath $backup
    if ($saved.Count -ne 2 -or $saved[0].Name -cne '3' -or $saved[1].Name -cne '4') {
        throw 'El respaldo de Carpetas azules no es valido.'
    }
    $key = $machine.CreateSubKey($sub)
    foreach ($item in $saved) {
        if ($Operacion -eq 'Aplicar') {
            $key.SetValue([string]$item.Name, "$icon,0", 'String')
        } elseif ($item.Exists) {
            $kind = [Microsoft.Win32.RegistryValueKind][int]$item.Kind
            $value = switch ($kind.ToString()) {
                'Binary' { ,([byte[]]$item.Value) }
                'MultiString' { ,([string[]]$item.Value) }
                'None' { ,([byte[]]$item.Value) }
                default { $item.Value }
            }
            $key.SetValue([string]$item.Name, $value, $kind)
        } else {
            $key.DeleteValue([string]$item.Name, $false)
        }
    }
    exit 0
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
} finally {
    if ($key) { $key.Dispose() }
    $machine.Dispose()
}

# Checks MSI UI metadata and installed shortcut without opening the application.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$MsiPath,
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$InstallDirectory,
    [string]$LogDirectory = 'artifacts/msi-logs'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$msi = (Resolve-Path -LiteralPath $MsiPath).Path
$publish = (Resolve-Path -LiteralPath $PublishDirectory).Path
$install = Join-Path ([IO.Path]::GetFullPath($InstallDirectory)) 'Custom install path'
$logs = [IO.Path]::GetFullPath($LogDirectory)
if (Test-Path -LiteralPath $install) { throw 'Use a new, empty installation test directory.' }
New-Item -ItemType Directory -Force -Path $logs | Out-Null

$installer = New-Object -ComObject WindowsInstaller.Installer
$database = $installer.OpenDatabase($msi, 0)
function Get-MsiValue([string]$Query) {
    $view = $database.OpenView($Query)
    try {
        [void]$view.Execute()
        $record = $view.Fetch()
        if ($null -eq $record) { return $null }
        try { return $record.StringData(1) }
        finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($record) }
    } finally {
        [void]$view.Close()
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
    }
}
try {
    $productName = Get-MsiValue 'SELECT `Value` FROM `Property` WHERE `Property` = ''ProductName'''
    foreach ($dialog in @('WelcomeDlg', 'InstallDirDlg', 'BrowseDlg', 'VerifyReadyDlg', 'ExitDialog')) {
        if (-not (Get-MsiValue "SELECT ``Dialog`` FROM ``Dialog`` WHERE ``Dialog`` = '$dialog'")) {
            throw "Missing MSI wizard dialog: $dialog"
        }
    }
    $installDirBinding = Get-MsiValue 'SELECT `Value` FROM `Property` WHERE `Property` = ''WIXUI_INSTALLDIR'''
    Write-Host "MSI directory binding: $($installDirBinding | ConvertTo-Json -Compress)"
    if ($installDirBinding -ne 'INSTALLFOLDER') {
        throw 'The directory selection dialog is not bound to INSTALLFOLDER.'
    }
    if ((Get-MsiValue 'SELECT `Argument` FROM `ControlEvent` WHERE `Dialog_` = ''WelcomeDlg'' AND `Control_` = ''Next'' AND `Event` = ''NewDialog'' AND `Condition` = ''NOT Installed'' AND `Ordering` = 3') -ne 'InstallDirDlg') {
        throw 'Welcome must lead directly to directory selection.'
    }
    if ((Get-MsiValue 'SELECT `Argument` FROM `ControlEvent` WHERE `Dialog_` = ''InstallDirDlg'' AND `Control_` = ''ChangeFolder'' AND `Event` = ''SpawnDialog''') -ne 'BrowseDlg') {
        throw 'The folder browse button is not connected to BrowseDlg.'
    }
    if ((Get-MsiValue 'SELECT `Icon_` FROM `Shortcut` WHERE `Shortcut` = ''StartMenuShortcut''') -ne 'FsForge.exe') {
        throw 'The shortcut must reference the embedded icon with an exe extension.'
    }
    if ((Get-MsiValue 'SELECT `IconIndex` FROM `Shortcut` WHERE `Shortcut` = ''StartMenuShortcut''') -ne '0') {
        throw 'The shortcut icon index must be zero.'
    }
    if ((Get-MsiValue 'SELECT `Icon_` FROM `Shortcut` WHERE `Shortcut` = ''DesktopShortcut''') -ne 'FsForge.exe') {
        throw 'The desktop shortcut must reference the embedded icon with an exe extension.'
    }
    if ((Get-MsiValue 'SELECT `IconIndex` FROM `Shortcut` WHERE `Shortcut` = ''DesktopShortcut''') -ne '0') {
        throw 'The desktop shortcut icon index must be zero.'
    }
    if (-not (Get-MsiValue 'SELECT `Name` FROM `Icon` WHERE `Name` = ''FsForge.exe''')) {
        throw 'The MSI does not contain the shortcut icon.'
    }
    foreach ($action in @(
        @{ Id = 'RegisterExplorerMenu'; Switch = '--register-explorer-menu' },
        @{ Id = 'UnregisterExplorerMenu'; Switch = '--unregister-explorer-menu' }
    )) {
        if ((Get-MsiValue "SELECT ``Target`` FROM ``CustomAction`` WHERE ``Action`` = '$($action.Id)'") -ne $action.Switch) {
            throw "The custom action $($action.Id) does not start FsForge.exe with $($action.Switch)."
        }
    }
    if ((Get-MsiValue 'SELECT `Argument` FROM `ControlEvent` WHERE `Dialog_` = ''ExitDialog'' AND `Control_` = ''Finish'' AND `Event` = ''DoAction'' AND `Argument` = ''RegisterExplorerMenu''') -ne 'RegisterExplorerMenu') {
        throw 'The Explorer menu checkbox of the last page is not connected to RegisterExplorerMenu.'
    }
    if (-not (Get-MsiValue 'SELECT `Value` FROM `Property` WHERE `Property` = ''WIXUI_EXITDIALOGOPTIONALCHECKBOXTEXT''')) {
        throw 'The last page has no Explorer menu checkbox.'
    }
    if ((Get-MsiValue 'SELECT `Condition` FROM `InstallExecuteSequence` WHERE `Action` = ''UnregisterExplorerMenu''') -notmatch 'REMOVE~="ALL"') {
        throw 'Uninstallation does not remove the Explorer menu item.'
    }
    Write-Host 'MSI wizard metadata verified: destination folder, browse dialog, navigation, embedded shortcut icon and Explorer menu actions.'
} finally {
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($database)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($installer)
}

function Invoke-Msi([string[]]$Arguments) {
    $process = Start-Process msiexec.exe -ArgumentList $Arguments -Wait -PassThru
    if ($process.ExitCode -notin @(0, 3010)) { throw "msiexec failed with exit code $($process.ExitCode). See $logs." }
}
$shortcutPath = $null
$desktopShortcutPath = $null
$explorerVerbKey = 'HKCU:\Software\Classes\SystemFileAssociations\.sqfs\shell\FsForge.Open'
$explorerVerbCommandKey = "$explorerVerbKey\command"
$explorerOpenWithKey = 'HKCU:\Software\Classes\.sqfs\OpenWithList\FsForge.exe'
$explorerStateKey = 'HKCU:\Software\FsForge\ExplorerMenu'
if (Test-Path -LiteralPath $explorerStateKey) { throw 'Run the test for a Windows user without the FsForge Explorer menu item.' }
try {
    Invoke-Msi @('/i', "`"$msi`"", '/qn', '/norestart', "INSTALLFOLDER=`"$install`"", '/L*v', "`"$logs/install.log`"")
    $sourceFiles = @(Get-ChildItem -LiteralPath $publish -File -Recurse)
    $installedFiles = @(Get-ChildItem -LiteralPath $install -File -Recurse)
    if ($sourceFiles.Count -ne $installedFiles.Count) { throw 'Installed file count does not match the publish directory.' }
    foreach ($file in $sourceFiles) {
        $relative = [IO.Path]::GetRelativePath($publish, $file.FullName)
        $destination = Join-Path $install $relative
        if (-not (Test-Path -LiteralPath $destination -PathType Leaf)) { throw "Missing installed file: $relative" }
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $destination).Hash) {
            throw "Installed file hash mismatch: $relative"
        }
    }
    Write-Host "MSI installation verified: $($sourceFiles.Count) files, SHA-256 matches; custom path with spaces."
    foreach ($folder in @([Environment]::GetFolderPath('CommonPrograms'), [Environment]::GetFolderPath('Programs'))) {
        $candidate = Join-Path $folder "$productName/$productName.lnk"
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { $shortcutPath = $candidate; break }
    }
    if (-not $shortcutPath) { throw 'The installed Start menu shortcut is missing.' }
    foreach ($folder in @([Environment]::GetFolderPath('CommonDesktopDirectory'), [Environment]::GetFolderPath('Desktop'))) {
        $candidate = Join-Path $folder "$productName.lnk"
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { $desktopShortcutPath = $candidate; break }
    }
    if (-not $desktopShortcutPath) { throw 'The installed Desktop shortcut is missing.' }
    $shell = New-Object -ComObject WScript.Shell
    try {
        foreach ($sInfo in @(
            @{ Path = $shortcutPath; Name = 'Start menu shortcut' },
            @{ Path = $desktopShortcutPath; Name = 'Desktop shortcut' }
        )) {
            $shortcut = $shell.CreateShortcut($sInfo.Path)
            try {
                if ($shortcut.TargetPath -ne (Join-Path $install 'FsForge.exe')) { throw "Incorrect $($sInfo.Name) target." }
                if ($shortcut.WorkingDirectory.TrimEnd('\') -ne $install.TrimEnd('\')) { throw "Incorrect $($sInfo.Name) working directory." }
                if ($shortcut.IconLocation -notmatch '^(.*),\s*0$') { throw "The $($sInfo.Name) does not use an explicit icon at index zero." }
                $iconPath = $Matches[1].Trim('"')
                if (-not (Test-Path -LiteralPath $iconPath -PathType Leaf)) { throw "$($sInfo.Name) icon file missing: $iconPath" }
                $iconBytes = [IO.File]::ReadAllBytes($iconPath)
                if ($iconBytes.Length -lt 6 -or [BitConverter]::ToUInt16($iconBytes, 0) -ne 0 -or [BitConverter]::ToUInt16($iconBytes, 2) -ne 1 -or [BitConverter]::ToUInt16($iconBytes, 4) -eq 0) {
                    throw "The Windows Installer icon cache does not contain valid ICO data for $($sInfo.Name)."
                }
                Write-Host "$($sInfo.Name) verified: target, working directory and valid cached ICO ($($shortcut.IconLocation))."
            } finally {
                [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shortcut)
            }
        }
    } finally {
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)
    }

    # The checkbox of the last page starts the installed program with this switch (a silent install shows no page).
    $exe = Join-Path $install 'FsForge.exe'
    $process = Start-Process -FilePath $exe -ArgumentList '--register-explorer-menu' -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "FsForge.exe --register-explorer-menu failed with exit code $($process.ExitCode)." }
    $verbCommand = (Get-Item -LiteralPath $explorerVerbCommandKey -ErrorAction SilentlyContinue)
    if (-not $verbCommand -or $verbCommand.GetValue('') -ne "`"$exe`" `"%1`"") { throw 'The Explorer menu command for .sqfs files is missing or wrong.' }
    $verbTitle = (Get-Item -LiteralPath $explorerVerbKey).GetValue('MUIVerb')
    if ($verbTitle -notmatch 'FsForge') { throw "Unexpected Explorer menu title: $verbTitle" }
    if (-not (Test-Path -LiteralPath $explorerOpenWithKey)) { throw 'FsForge is not in the "Open with" list of .sqfs files.' }
    if (-not (Test-Path -LiteralPath $explorerStateKey)) { throw 'The Explorer menu state was not recorded.' }
    Write-Host "Explorer menu item verified: $verbTitle -> $($verbCommand.GetValue(''))"
} finally {
    Invoke-Msi @('/x', "`"$msi`"", '/qn', '/norestart', '/L*v', "`"$logs/uninstall.log`"")
}
if (Test-Path -LiteralPath $explorerVerbKey) { throw 'The Explorer menu item remains after uninstall.' }
if (Test-Path -LiteralPath $explorerStateKey) { throw 'The Explorer menu state remains after uninstall.' }
if (Test-Path -LiteralPath $explorerOpenWithKey) { throw 'FsForge remains in the "Open with" list after uninstall.' }
Write-Host 'Explorer menu removal on uninstall verified.'
if (Test-Path -LiteralPath $install) { throw 'Installation directory remains after uninstall.' }
if ($shortcutPath -and (Test-Path -LiteralPath $shortcutPath)) { throw 'Start menu shortcut remains after uninstall.' }
if ($desktopShortcutPath -and (Test-Path -LiteralPath $desktopShortcutPath)) { throw 'Desktop shortcut remains after uninstall.' }
Write-Host 'MSI uninstallation verified: application directory and shortcuts removed.'

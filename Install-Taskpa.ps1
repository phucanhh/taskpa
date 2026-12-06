# Taskpa - One-click Desktop and Start Menu Shortcut Creator
$TargetFile = "d:\taskpa\publish\Taskpa.exe"
$WshShell = New-Object -ComObject WScript.Shell

# 1. Desktop Shortcut
$DesktopFolder = [System.Environment]::GetFolderPath('Desktop')
$DesktopShortcut = $WshShell.CreateShortcut("$DesktopFolder\Taskpa.lnk")
$DesktopShortcut.TargetPath = $TargetFile
$DesktopShortcut.WorkingDirectory = "d:\taskpa\publish"
$DesktopShortcut.Description = "Taskpa - Smart Dock & Dynamic Island"
$DesktopShortcut.Save()
Write-Host " [OK] Created Desktop Shortcut: $DesktopFolder\Taskpa.lnk" -ForegroundColor Green

# 2. Start Menu Shortcut
$StartMenuFolder = [System.Environment]::GetFolderPath('StartMenu')
$StartShortcut = $WshShell.CreateShortcut("$StartMenuFolder\Programs\Taskpa.lnk")
$StartShortcut.TargetPath = $TargetFile
$StartShortcut.WorkingDirectory = "d:\taskpa\publish"
$StartShortcut.Description = "Taskpa - Smart Dock & Dynamic Island"
$StartShortcut.Save()
Write-Host " [OK] Created Start Menu Shortcut: $StartMenuFolder\Programs\Taskpa.lnk" -ForegroundColor Green

Write-Host " [SUCCESS] Taskpa shortcuts are ready! You can launch Taskpa anytime from Desktop or Start Menu." -ForegroundColor Cyan


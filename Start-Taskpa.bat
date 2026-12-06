@echo off
powershell -NoProfile -WindowStyle Hidden -Command "Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{CommandLine = 'd:\taskpa\publish\Taskpa.exe'}"
exit

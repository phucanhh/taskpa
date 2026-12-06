Set WshShell = CreateObject("WScript.Shell")
WshShell.Run "powershell -NoProfile -WindowStyle Hidden -Command ""Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{CommandLine = 'd:\taskpa\publish\Taskpa.exe'}""", 0, False
Set WshShell = Nothing

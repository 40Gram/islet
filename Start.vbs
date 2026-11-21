Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")
q = Chr(34)
d = fso.GetParentFolderName(WScript.ScriptFullName)
sh.CurrentDirectory = d
logDir = sh.ExpandEnvironmentStrings("%AppData%") & "\DynamicIsland"
If Not fso.FolderExists(logDir) Then fso.CreateFolder(logDir)
logFile = logDir & "\launch.log"
dn = sh.ExpandEnvironmentStrings("%ProgramFiles%") & "\dotnet\dotnet.exe"
If Not fso.FileExists(dn) Then
  dn = "dotnet"
  If sh.Run("cmd /c where dotnet >nul 2>nul", 0, True) <> 0 Then
    MsgBox ChrW(1053) & ChrW(1077) & ChrW(32) & ChrW(1085) & ChrW(1072) & ChrW(1081) & ChrW(1076) & ChrW(1077) & ChrW(1085) & ChrW(32) & ChrW(46) & ChrW(78) & ChrW(69) & ChrW(84) & ChrW(46) & ChrW(32) & ChrW(1047) & ChrW(1072) & ChrW(1087) & ChrW(1091) & ChrW(1089) & ChrW(1090) & ChrW(1080) & ChrW(1090) & ChrW(1077) & ChrW(32) & ChrW(73) & ChrW(110) & ChrW(115) & ChrW(116) & ChrW(97) & ChrW(108) & ChrW(108) & ChrW(46) & ChrW(98) & ChrW(97) & ChrW(116) & ChrW(32) & ChrW(1074) & ChrW(32) & ChrW(1087) & ChrW(1072) & ChrW(1087) & ChrW(1082) & ChrW(1077) & ChrW(32) & ChrW(1087) & ChrW(1088) & ChrW(1086) & ChrW(1075) & ChrW(1088) & ChrW(1072) & ChrW(1084) & ChrW(1084) & ChrW(1099) & ChrW(44) & ChrW(32) & ChrW(1086) & ChrW(1085) & ChrW(32) & ChrW(1074) & ChrW(1089) & ChrW(1105) & ChrW(32) & ChrW(1091) & ChrW(1089) & ChrW(1090) & ChrW(1072) & ChrW(1085) & ChrW(1086) & ChrW(1074) & ChrW(1080) & ChrW(1090) & ChrW(32) & ChrW(1089) & ChrW(1072) & ChrW(1084) & ChrW(46), 48, "Dynamic Island"
    WScript.Quit
  End If
End If
dll = d & "\app\DynamicIsland.dll"

' Rebuild automatically when the unpacked sources are newer than the built app.
If fso.FileExists(dll) Then
  built = fso.GetFile(dll).DateLastModified
  stale = False
  For Each srcFile In fso.GetFolder(d).Files
    ext = LCase(fso.GetExtensionName(srcFile.Name))
    If ext = "cs" Or ext = "xaml" Or ext = "csproj" Then
      If srcFile.DateLastModified > built Then stale = True
    End If
  Next
  If stale Then
    buildCmd = "echo Updating, please wait... & " & _
               q & dn & q & " publish -c Release -r win-x64 --self-contained false -o " & q & d & "\app" & q & _
               " || pause"
    sh.Run "cmd /c " & q & buildCmd & q, 1, True
  End If
End If

If fso.FileExists(dll) Then
  args = q & dn & q & " " & q & dll & q
Else
  args = q & dn & q & " run -c Release"
End If
sh.Run "cmd /c " & q & args & " > " & q & logFile & q & " 2>&1" & q, 0, False

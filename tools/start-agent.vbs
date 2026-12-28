Option Explicit
' Hidden per-user launcher for OpenTwainPrint.Agent (interactive session, not Session 0).
' Optional first argument: headless  → OTP_HEADLESS=1 (no Avalonia window).
' Optional otp-user.env in this folder: KEY=value lines applied to the process environment.

Dim fso, sh, dir, exe, arg, wmi, procs, envPath, tf, line, eq, keyName, keyVal
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
exe = dir & "\OpenTwainPrint.Agent.exe"
If Not fso.FileExists(exe) Then
  WScript.Quit 1
End If

envPath = dir & "\otp-user.env"
If fso.FileExists(envPath) Then
  Set tf = fso.OpenTextFile(envPath, 1)
  Do Until tf.AtEndOfStream
    line = Trim(tf.ReadLine)
    If Len(line) > 0 And Left(line, 1) <> "#" Then
      eq = InStr(line, "=")
      If eq > 1 Then
        keyName = Trim(Left(line, eq - 1))
        keyVal = Mid(line, eq + 1)
        If Len(keyName) > 0 Then
          sh.Environment("Process")(keyName) = keyVal
        End If
      End If
    End If
  Loop
  tf.Close
End If

arg = ""
If WScript.Arguments.Count > 0 Then
  arg = LCase(Trim(WScript.Arguments(0)))
End If
If arg = "headless" Then
  sh.Environment("Process")("OTP_HEADLESS") = "1"
End If

On Error Resume Next
Set wmi = GetObject("winmgmts:\\.\root\cimv2")
Set procs = wmi.ExecQuery("SELECT ProcessId FROM Win32_Process WHERE Name = 'OpenTwainPrint.Agent.exe'")
If Err.Number = 0 Then
  If procs.Count > 0 Then
    WScript.Quit 0
  End If
End If
Err.Clear
On Error GoTo 0

sh.CurrentDirectory = dir
sh.Run """" & exe & """", 0, False

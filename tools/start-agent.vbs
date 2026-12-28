Option Explicit
' Hidden per-user launcher for OpenTwainPrint.Agent (interactive session, not Session 0).
' Optional first argument: headless -> OTP_HEADLESS=1 (no Avalonia window).
' Optional otp-user.env in this folder: KEY=value lines applied to the process environment.
' Second click: if this install's Agent is already running, open the desktop window.
' This file must stay ASCII so Windows Script Host can parse it.

Dim fso, sh, dir, exe, desktop, arg, envPath, tf, line, eq, keyName, keyVal
Dim wmi, procs, proc, agentPath, myPid, otherPid, desktopRunning, url, cmd
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
exe = dir & "\OpenTwainPrint.Agent.exe"
desktop = dir & "\desktop\OpenTwainPrint.Desktop.exe"
url = "http://127.0.0.1:19876"
If Not fso.FileExists(exe) Then
  MsgBox "OpenTwainPrint.Agent.exe was not found." & vbCrLf & dir, 16, "OpenTwainPrint"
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

myPid = 0
otherPid = 0
desktopRunning = False
On Error Resume Next
Set wmi = GetObject("winmgmts:\\.\root\cimv2")
Set procs = wmi.ExecQuery("SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name = 'OpenTwainPrint.Agent.exe'")
If Err.Number = 0 Then
  For Each proc In procs
    agentPath = ""
    If Not IsNull(proc.ExecutablePath) Then agentPath = proc.ExecutablePath
    If StrComp(agentPath, exe, 1) = 0 Then
      myPid = proc.ProcessId
    Else
      otherPid = proc.ProcessId
    End If
  Next
End If
Err.Clear
Set procs = wmi.ExecQuery("SELECT ProcessId FROM Win32_Process WHERE Name = 'OpenTwainPrint.Desktop.exe'")
If Err.Number = 0 Then
  For Each proc In procs
    desktopRunning = True
    Exit For
  Next
End If
Err.Clear
On Error GoTo 0

If myPid > 0 Then
  If arg <> "headless" And Not desktopRunning Then LaunchDesktop myPid
  WScript.Quit 0
End If

If otherPid > 0 Then
  MsgBox "OpenTwainPrint cannot start: another Agent is already using 127.0.0.1:19876 (PID " & otherPid & ")." & vbCrLf & vbCrLf & "End OpenTwainPrint.Agent in Task Manager, then try again. A local dotnet run also occupies this port.", 48, "OpenTwainPrint"
  WScript.Quit 1
End If

sh.CurrentDirectory = dir
sh.Run """" & exe & """", 0, False
WScript.Quit 0

Sub LaunchDesktop(parentPid)
  If Not fso.FileExists(desktop) Then Exit Sub
  cmd = """" & desktop & """ --agent-url " & url & " --parent-pid " & CStr(parentPid)
  sh.Run cmd, 1, False
End Sub

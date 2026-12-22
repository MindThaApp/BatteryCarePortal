<#
Starts a program on a new, hidden desktop (CreateDesktop, then CreateProcess with that desktop in STARTUPINFO), waits for it,
and returns its exit code. Its windows never appear on the desktop the user works on and never take the keyboard; programs it
starts itself run on the same hidden desktop. The desktop is closed when the program ends.

Use:  . .\scripts\hidden-desktop.ps1
      $code = Invoke-OnHiddenDesktop -Exe <path> -Arguments "<args>" [-WorkingDirectory <folder>] [-TimeoutSeconds 900]
A program still running at the timeout is ended (exit code -3 is returned); nothing else is ever stopped.
#>
if (-not ("BcpHiddenDesktop" -as [type])) {
  Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class BcpHiddenDesktop {
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  struct SI {
    public int cb;
    public string r, d, t;
    public int x, y, xs, ys, xc, yc, fa, fl;
    public short sw, rs;
    public IntPtr rr, i, o, e;
  }

  [StructLayout(LayoutKind.Sequential)]
  struct PI {
    public IntPtr hP, hT;
    public int pid, tid;
  }

  [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
  static extern IntPtr CreateDesktop(string n, IntPtr d, IntPtr dm, int f, uint a, IntPtr sa);

  [DllImport("user32.dll")]
  static extern bool CloseDesktop(IntPtr h);

  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
  static extern bool CreateProcess(string app, string cmd, IntPtr pa, IntPtr ta, bool inh, uint fl, IntPtr env, string cwd, ref SI si, out PI pi);

  [DllImport("kernel32.dll")]
  static extern uint WaitForSingleObject(IntPtr h, uint ms);

  [DllImport("kernel32.dll")]
  static extern bool GetExitCodeProcess(IntPtr h, out uint c);

  [DllImport("kernel32.dll")]
  static extern bool TerminateProcess(IntPtr h, uint c);

  [DllImport("kernel32.dll")]
  static extern bool CloseHandle(IntPtr h);

  public static int Run(string desk, string exe, string args, string cwd, uint timeoutMs) {
    IntPtr d = CreateDesktop(desk, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
    if (d == IntPtr.Zero) throw new Exception("CreateDesktop failed " + Marshal.GetLastWin32Error());
    try {
      var si = new SI();
      si.cb = Marshal.SizeOf(typeof(SI));
      si.d = "winsta0\\" + desk;
      PI pi;
      var cmd = "\"" + exe + "\" " + args;
      if (!CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, cwd, ref si, out pi))
        throw new Exception("CreateProcess failed " + Marshal.GetLastWin32Error());
      try {
        if (WaitForSingleObject(pi.hP, timeoutMs) == 0x102) {
          TerminateProcess(pi.hP, 99);
          WaitForSingleObject(pi.hP, 8000);
          return -3;
        }
        uint c;
        GetExitCodeProcess(pi.hP, out c);
        return (int)c;
      } finally {
        CloseHandle(pi.hT);
        CloseHandle(pi.hP);
      }
    } finally {
      CloseDesktop(d);
    }
  }
}
'@
}

function Invoke-OnHiddenDesktop {
  param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$Arguments = "",
    [string]$WorkingDirectory = "",
    [int]$TimeoutSeconds = 900
  )
  $path = (Resolve-Path $Exe).Path
  if (-not $WorkingDirectory) { $WorkingDirectory = Split-Path -Parent $path }
  $desk = "bcp-check-" + [guid]::NewGuid().ToString("N").Substring(0, 8)
  return [BcpHiddenDesktop]::Run($desk, $path, $Arguments, $WorkingDirectory, [uint32]($TimeoutSeconds * 1000))
}

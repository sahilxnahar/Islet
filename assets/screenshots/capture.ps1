# Islet - a Dynamic Island and utility suite for Windows.
# Sahil Nahar
#
# Refreshes the screenshots in README.md from a running Islet.
#
#   Islet.exe --open
#   pwsh -File assets\screenshots\capture.ps1
#
# Two rules are built in, and both are here because they were learned the hard way.
#
# 1. It will not save a file until it has confirmed, through UI Automation, that the
#    page on screen is the page that was asked for. Select() can report success and
#    leave a different page showing; a run that trusted it produced a file named
#    shortcuts.png containing the Text replacements page.
#
# 2. Only the pages named at the bottom are ever captured. Text replacements,
#    Clipboard history, Shelf and scratchpad and Watch show the user's own content -
#    addresses, bank details, whatever was last copied - and these screenshots go into
#    a public repository. Do not add them, not even to see how they look.
#
# It uses PrintWindow, so a window sitting on top of Islet does not get into the
# picture, and Islet does not have to be raised over what the user is doing.

param([string]$OutDir = $PSScriptRoot)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rt, B; }
}
'@
$proc = @(Get-Process Islet -EA SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 })[0]
$hwnd = $proc.MainWindowHandle
$root = [System.Windows.Automation.AutomationElement]::RootElement
$win = $null
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children,
  (New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'Window')))) {
  if ($w.Current.Name -match 'Islet' -and $w.Current.NativeWindowHandle -eq [int]$hwnd) { $win = $w; break }
}

# Which sidebar item is SELECTED right now - the page's own identity, not the one we asked for.
function Get-SelectedPage {
  $items = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
      [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
      [System.Windows.Automation.ControlType]::RadioButton)))
  foreach ($i in $items) {
    try {
      $p = $i.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
      if ($p.Current.IsSelected -and $i.Current.Name -and $i.Current.Name.Length -gt 1) { return $i.Current.Name }
    } catch { }
  }
  return '<none>'
}

function Save-Page([string]$page, [string]$file) {
  $items = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
      [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
      [System.Windows.Automation.ControlType]::RadioButton)))
  $hit = $null
  foreach ($i in $items) { if ($i.Current.Name -eq $page) { $hit = $i; break } }
  if (-not $hit) { "  REFUSED $file : no sidebar item named '$page'"; return }
  $hit.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
  Start-Sleep -Milliseconds 1600
  $actual = Get-SelectedPage
  if ($actual -ne $page) { "  REFUSED $file : asked for '$page', the app is showing '$actual'"; return }
  $r = New-Object W+R; [void][W]::GetWindowRect($hwnd, [ref]$r)
  $bmp = New-Object System.Drawing.Bitmap ($r.Rt - $r.L), ($r.B - $r.T)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $dc = $g.GetHdc(); $ok = [W]::PrintWindow($hwnd, $dc, 2); $g.ReleaseHdc($dc); $g.Dispose()
  if (-not $ok) { "  REFUSED $file : PrintWindow failed"; $bmp.Dispose(); return }
  $bmp.Save((Join-Path $OutDir $file), [System.Drawing.Imaging.ImageFormat]::Png)
  "  OK      $file : confirmed showing '$actual'"
  $bmp.Dispose()
}

Save-Page 'Shortcuts' 'shortcuts.png'
Save-Page 'Upkeep'    'upkeep.png'
Save-Page 'Home'      'home.png'
Save-Page 'Mouse and keyboard' 'mouse-and-keyboard.png'

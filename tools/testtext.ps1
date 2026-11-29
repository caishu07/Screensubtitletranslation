<#
    在屏幕上放一条"假字幕"，用来测试屏幕字幕翻译的抓图 → OCR → 翻译 → 覆盖层流程。
    用法： powershell -STA -ExecutionPolicy Bypass -File testtext.ps1 -Text "日本語の字幕" -X 200 -Y 600 -W 1200 -H 140
#>
param(
    [string]$Text = "そんなこと、本当に言ったのか？",
    [int]$X = 200,
    [int]$Y = 600,
    [int]$W = 1200,
    [int]$H = 140,
    [int]$Seconds = 180,
    [switch]$TwoLines
)

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class TT {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
}
"@
[void][TT]::SetProcessDpiAwarenessContext([IntPtr](-4))

$form = New-Object System.Windows.Forms.Form
$form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None
$form.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
$form.SetBounds($X, $Y, $W, $H)
$form.BackColor = [System.Drawing.Color]::Black
$form.TopMost = $true
$form.ShowInTaskbar = $false

$label = New-Object System.Windows.Forms.Label
$label.Dock = [System.Windows.Forms.DockStyle]::Fill
$label.TextAlign = [System.Drawing.ContentAlignment]::MiddleCenter
$label.ForeColor = [System.Drawing.Color]::White
$label.BackColor = [System.Drawing.Color]::Black
$label.Font = New-Object System.Drawing.Font("Microsoft YaHei UI", 22, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
$label.Text = $Text
$form.Controls.Add($label)

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = $Seconds * 1000
$timer.Add_Tick({ $form.Close() })
$timer.Start()

[void]$form.Show()
[System.Windows.Forms.Application]::Run($form)

<#
Themes/Colors.xaml の各テーマ辞書のうち、生成区間（目印のコメント以降）を作り直す。

WinUI の generic.xaml では ButtonBackground などの部品ごとのブラシが
ControlFillColorDefaultBrush などへの StaticResource の別名として定義されていて、
アプリ側で元のブラシを上書きしても部品には反映されない。
そこで、Colors.xaml の手書き区間で上書きしたブラシを指している別名を探し、同じ色で上書きする。

使い方: pwsh tools/generate-theme-aliases.ps1 [-WinUIVersion 2.7.2]
#>
param(
    [string]$WinUIVersion = '2.7.2'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$colorsPath = Join-Path $repoRoot 'src/YMM4Launcher/Themes/Colors.xaml'
$genericPath = Join-Path $env:USERPROFILE ".nuget/packages/microsoft.windowsappsdk.winui/$WinUIVersion/lib/net6.0-windows10.0.17763.0/Microsoft.WinUI/Themes/generic.xaml"
if (-not (Test-Path $genericPath)) {
    throw "generic.xaml が見つかりません: $genericPath。先に dotnet restore を実行してください。"
}

$marker = '            <!--  ここから下は generic.xaml の別名を上と同じ色に向け直したもの。tools/generate-theme-aliases.ps1 で生成  -->'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$generic = [IO.File]::ReadAllText($genericPath)
$colors = [IO.File]::ReadAllText($colorsPath, [Text.Encoding]::UTF8)

# 前回の生成区間を取り除く
$colors = [regex]::Replace($colors, "(?s)\r?\n$([regex]::Escape($marker)).*?(?=\r?\n        </ResourceDictionary>)", '')

$extra = [ordered]@{
    'ControlAltFillColorTertiaryBrush'           = 'ControlHover'
    'ControlAltFillColorQuarternaryBrush'        = 'ControlPressed'
    'ControlAltFillColorDisabledBrush'           = 'Panel'
    'ControlStrongStrokeColorDisabledBrush'      = 'TextDisabled'
    'TextOnAccentFillColorDisabledBrush'         = 'TextDisabled'
    'SubtleFillColorDisabledBrush'               = 'Panel'
    'ControlSolidFillColorDefaultBrush'          = 'Control'
    'ControlStrongFillColorDisabledBrush'        = 'TextDisabled'
    'SolidBackgroundFillColorTertiaryBrush'      = 'Background'
    'SolidBackgroundFillColorQuarternaryBrush'   = 'Panel'
    'SystemControlBackgroundChromeMediumLowBrush' = 'Control'
    'SystemControlForegroundBaseHighBrush'       = 'Text'
    'SystemControlForegroundBaseMediumBrush'     = 'TextSecondary'
    'SystemControlHighlightAccentBrush'          = 'Accent'
    'LayerOnAcrylicFillColorDefaultBrush'        = 'Control'
    'LayerOnMicaBaseAltFillColorDefaultBrush'    = 'Panel'
}
$transparentTargets = @('SubtleFillColorTransparentBrush', 'ControlFillColorTransparentBrush', 'SystemControlTransparentBrush')

$manualKeys = @{}
foreach ($m in [regex]::Matches($colors, 'x:Key="([^"]+)"')) { $manualKeys[$m.Groups[1].Value] = $true }

$base = @{}
foreach ($m in [regex]::Matches($colors, '<SolidColorBrush x:Key="([^"]+)" Color="\{StaticResource Ymm(\w+)Color\}" />')) {
    $base[$m.Groups[1].Value] = $m.Groups[2].Value
}
foreach ($k in $extra.Keys) { $base[$k] = $extra[$k] }

function New-Section([string]$theme) {
    $dict = [regex]::Match($generic, "(?s)<ResourceDictionary x:Key=`"$theme`">(.*?)</ResourceDictionary>").Groups[1].Value
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine()
    [void]$sb.Append($marker)
    $seen = @{}
    foreach ($k in $extra.Keys) {
        if ($manualKeys[$k]) { continue }
        [void]$sb.Append("`r`n            <SolidColorBrush x:Key=`"$k`" Color=`"{StaticResource Ymm$($extra[$k])Color}`" />")
        $seen[$k] = $true
    }
    foreach ($m in [regex]::Matches($dict, '<StaticResource x:Key="([^"]+)" ResourceKey="([^"]+)"')) {
        $key = $m.Groups[1].Value
        $target = $m.Groups[2].Value
        if ($seen[$key] -or $manualKeys[$key]) { continue }
        if ($base.ContainsKey($target)) {
            [void]$sb.Append("`r`n            <SolidColorBrush x:Key=`"$key`" Color=`"{StaticResource Ymm$($base[$target])Color}`" />")
            $seen[$key] = $true
        }
        elseif ($transparentTargets -contains $target) {
            [void]$sb.Append("`r`n            <SolidColorBrush x:Key=`"$key`" Color=`"Transparent`" />")
            $seen[$key] = $true
        }
    }
    $sb.ToString()
}

foreach ($theme in 'Default', 'Light') {
    $section = New-Section $theme
    $start = $colors.IndexOf("<ResourceDictionary x:Key=`"$theme`">")
    $end = $colors.IndexOf("`n        </ResourceDictionary>", $start)
    $insertAt = if ($colors[$end - 1] -eq "`r") { $end - 1 } else { $end }
    $colors = $colors.Insert($insertAt, $section)
}

[IO.File]::WriteAllText($colorsPath, $colors, $utf8)
Write-Host "更新しました: $colorsPath"

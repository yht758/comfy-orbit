param(
    [string]$WebView2Version = "1.0.2535.41"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path $root "dist"
$wvDir = Join-Path $dist "webview2"
$srcDir = Join-Path $root "src"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "未找到 .NET Framework 4.x x64 编译器：$csc"
}

New-Item -ItemType Directory -Force -Path $dist | Out-Null
New-Item -ItemType Directory -Force -Path $wvDir | Out-Null

$coreDll = Join-Path $wvDir "Microsoft.Web.WebView2.Core.dll"
$winFormsDll = Join-Path $wvDir "Microsoft.Web.WebView2.WinForms.dll"
$loaderDll = Join-Path $wvDir "WebView2Loader.dll"

if (-not ((Test-Path $coreDll) -and (Test-Path $winFormsDll) -and (Test-Path $loaderDll))) {
    Write-Host "正在从官方 NuGet 下载 Microsoft.Web.WebView2 $WebView2Version ..."
    $tmpRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("wv2_" + [Guid]::NewGuid().ToString("N"))
    $zipPath = Join-Path $tmpRoot "webview2.zip"
    $extractPath = Join-Path $tmpRoot "pkg"
    New-Item -ItemType Directory -Force -Path $extractPath | Out-Null
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $url = "https://www.nuget.org/api/v2/package/Microsoft.Web.WebView2/$WebView2Version"
        Invoke-WebRequest -Uri $url -OutFile $zipPath -UseBasicParsing
        Expand-Archive -Path $zipPath -DestinationPath $extractPath -Force

        $coreCand = @(
            (Join-Path $extractPath "lib\net462\Microsoft.Web.WebView2.Core.dll"),
            (Join-Path $extractPath "lib\net45\Microsoft.Web.WebView2.Core.dll")
        ) | Where-Object { Test-Path $_ } | Select-Object -First 1

        $wfCand = @(
            (Join-Path $extractPath "lib\net462\Microsoft.Web.WebView2.WinForms.dll"),
            (Join-Path $extractPath "lib\net45\Microsoft.Web.WebView2.WinForms.dll")
        ) | Where-Object { Test-Path $_ } | Select-Object -First 1

        $ldCand = Join-Path $extractPath "runtimes\win-x64\native\WebView2Loader.dll"

        if (-not $coreCand -or -not $wfCand -or -not (Test-Path $ldCand)) {
            throw "NuGet 包内未找到预期 DLL（lib/net462|net45 或 runtimes/win-x64/native）。"
        }

        Copy-Item $coreCand $coreDll -Force
        Copy-Item $wfCand $winFormsDll -Force
        Copy-Item $ldCand $loaderDll -Force
    }
    finally {
        Remove-Item $tmpRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "正在生成应用图标 ..."
$iconMakerExe = Join-Path $dist "IconMaker.exe"
$icoPath = Join-Path $dist "ComfyOrbit.ico"
$pngPath = Join-Path $dist "ComfyOrbit-Icon.png"
& $csc /nologo /target:exe /optimize+ /out:$iconMakerExe /r:System.Drawing.dll (Join-Path $srcDir "IconMaker.cs")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $iconMakerExe $icoPath $pngPath
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Remove-Item $iconMakerExe,$pngPath -Force -ErrorAction SilentlyContinue

Write-Host "正在编译 ComfyOrbit.exe (x64) ..."
$outExe = Join-Path $dist "ComfyOrbit.exe"
$uiHtml = Join-Path $srcDir "ui.html"
$mainCs = Join-Path $srcDir "ComfyLauncher.cs"

& $csc /nologo /target:winexe /platform:x64 /optimize+ `
    /win32icon:$icoPath `
    /resource:"$uiHtml,ComfyOrbit.ui.html" `
    /out:$outExe `
    /r:System.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Core.dll,System.Web.Extensions.dll `
    /r:$coreDll `
    /r:$winFormsDll `
    $mainCs

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Remove-Item $icoPath -Force -ErrorAction SilentlyContinue

Copy-Item (Join-Path $root "config.example.json") (Join-Path $dist "config.example.json") -Force

Write-Host "运行内置自检 (--self-test) ..."
$p = Start-Process -FilePath $outExe -ArgumentList "--self-test" -Wait -PassThru -NoNewWindow
if ($p.ExitCode -ne 0) {
    throw "自检失败，退出码：$($p.ExitCode)"
}

Write-Host "构建成功：$outExe"
Write-Host "提示：复制 config.example.json 为 config.json 并填入你的 GCP 信息，或直接启动程序在「设置」页填写。"

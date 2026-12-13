param(
    [string]$QaRepo = 'G:\Project\SeaPowerAgyMCP',
    [string]$GameDir = 'G:\Program Files (x86)\Steam\steamapps\common\Sea Power'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root ('dist\qa-bridge-' + [guid]::NewGuid().ToString('N'))
foreach ($project in @('SeaPowerTestBridge', 'SeaPowerMcpContracts')) {
    $source = Join-Path $QaRepo "src\$project"
    foreach ($file in Get-ChildItem -LiteralPath $source -File -Recurse) {
        $relative = $file.FullName.Substring($source.Length + 1)
        if ($relative -match '^(bin|obj)[\\/]' -or $file.Extension -notin @('.cs', '.csproj')) {
            continue
        }
        $target = Join-Path $work "$project\$relative"
        New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target
    }
}

$ew = Join-Path $work 'SeaPowerTestBridge\DynamicEwReflectionAdapter.cs'
$text = [IO.File]::ReadAllText($ew)
$pattern = '(?ms)            if \(_ewAsm != null\).*?(?=            if \(_ewAsm == null\))'
$resolver = @'
            if (_ewAsm != null && GetStaticBool(_ewPluginType, "IsLoaded"))
                return true;

            _ewAsm = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type plugin = assembly.GetType("DynamicEwMod.EwPlugin");
                if (plugin == null)
                    continue;

                _ewAsm ??= assembly;
                if (GetStaticBool(plugin, "IsLoaded"))
                {
                    _ewAsm = assembly;
                    break;
                }
            }

'@
if ([regex]::Matches($text, $pattern).Count -ne 1) {
    throw 'Could not identify the QA bridge EW assembly resolver.'
}
[IO.File]::WriteAllText($ew, [regex]::Replace($text, $pattern, $resolver + [Environment]::NewLine))

$ir = Join-Path $work 'SeaPowerTestBridge\DynamicIrReflectionAdapter.cs'
$text = [IO.File]::ReadAllText($ir)
$pattern = '(?m)^                if \(!string.Equals\(assembly.GetName\(\).Name, "DynamicIrMod", StringComparison.OrdinalIgnoreCase\)\)\s+continue;\r?\n\r?\n'
if ([regex]::Matches($text, $pattern).Count -ne 1) {
    throw 'Could not identify the QA bridge IR assembly filter.'
}
[IO.File]::WriteAllText($ir, [regex]::Replace($text, $pattern, ''))

$driver = Join-Path $work 'SeaPowerTestBridge\BridgeMainThreadDriver.cs'
$text = [IO.File]::ReadAllText($driver)
$anchor = 'case "get_suite_health":'
if ([regex]::Matches($text, $anchor).Count -ne 1) { throw 'Missing bridge dispatch anchor.' }
$handler = @'
case "spear_cec":
                        CompleteOk(item, Deserialize<CecProbe>(req.PayloadJson).Run());
                        return;
case "spear_elint":
                        CompleteOk(item, Deserialize<ElintProbe>(req.PayloadJson).Run());
                        return;
                    case "get_suite_health":
'@
$tick = 'while (_queue.TryDequeue(out QueuedBridgeCommand cmd))'
if ([regex]::Matches($text, [regex]::Escape($tick)).Count -ne 1) { throw 'Missing bridge update anchor.' }
$text = $text.Replace($anchor, $handler).Replace($tick, "CecProbe.Tick();`n            $tick")
[IO.File]::WriteAllText($driver, $text)
Copy-Item (Join-Path $root 'tools\CecProbe.cs') (Join-Path $work 'SeaPowerTestBridge')
Copy-Item (Join-Path $root 'tools\ElintProbe.cs') (Join-Path $work 'SeaPowerTestBridge')
$projectFile = Join-Path $work 'SeaPowerTestBridge\SeaPowerTestBridge.csproj'
dotnet build $projectFile -c Release "-p:GameDir=$GameDir" -clp:ErrorsOnly | Out-Host
if ($LASTEXITCODE -ne 0) {
    throw 'SPEAR QA bridge build failed.'
}
Write-Output (Join-Path $work 'SeaPowerTestBridge\bin\Release')

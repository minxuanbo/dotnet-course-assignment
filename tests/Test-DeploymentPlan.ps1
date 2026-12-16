$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$runner = Join-Path $PSScriptRoot 'Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll'
$folder = [IO.Directory]::CreateTempSubdirectory('graduation-plan-')
try {
    Get-ChildItem "$root/database/*.sql" | Where-Object Name -Match '^(00[1-3]|0[1-8][05]|900|Grant-)' | Copy-Item -Destination $folder.FullName
    Get-ChildItem "$root/database/106-*.sql" | Copy-Item -Destination $folder.FullName
    foreach ($script in '110-extra.sql','090-first.sql','090-next.sql','089-ignore.sql','Grant-Ignore.sql','fixture.sql') {
        "SELECT 1; -- @AppLogin`nGO`nSELECT @AppLogin;" | Set-Content (Join-Path $folder.FullName $script)
    }
    $plan = dotnet $runner --deployment-plan $folder.FullName Graduation_Test
    if ($LASTEXITCODE) { throw '无法生成离线部署计划。' }
    $expected = '001 002 003 Grant-AppPermissions 010 Grant-RolePermissions 015 020 025 030 035 040 045 050 055 060 065 070 075 080 085 090 090 106 110'
    $actual = $plan | ForEach-Object { ($_ -split '\.')[0] -replace '^([0-9]+)-.*','$1' }
    if (($actual -join ' ') -ne $expected -or $plan[-4] -ne '090-first.sql @AppLogin=2' -or
        $plan[-3] -ne '090-next.sql @AppLogin=2' -or
        $plan[-2] -ne '106-global-statistics.sql @AppLogin=4') { throw "脚本顺序或参数错误 $plan" }
    'PASS 基线、两次授权、扩展排序与参数绑定，排除多余脚本'
    $demo = dotnet $runner --deployment-plan $folder.FullName Graduation_Demo
    if ($LASTEXITCODE -or ($demo -join '|') -ne (($plan + '900-demo-seed.sql') -join '|')) {
        throw 'Demo 须在扩展后单独加载 900，TEST 不加载。'
    }
    'PASS Demo 独立种子'
} finally {
    if ($folder.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and $folder.Name.StartsWith('graduation-plan-')) {
        $folder.Delete($true)
    }
}
